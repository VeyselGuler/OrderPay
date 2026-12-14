#!/usr/bin/env bash
# Çalışan API'ye karşı uçtan uca kısa kontrol: kayıt → sipariş → ödeme → çift tahsilat ve gizlilik.
# Kullanım: tests/smoke.sh http://localhost:5080
set -euo pipefail
api="${1:-http://localhost:5080}"
id="$(date +%s)$RANDOM"

check() { # açıklama, beklenen, gelen
  if [ "$2" != "$3" ]; then echo "HATA  $1: beklenen $2, gelen $3"; exit 1; fi
  echo "TAMAM $1"
}
status() { curl -s -o /dev/null -w '%{http_code}' "$@"; }

for _ in $(seq 60); do
  [ "$(status "$api/health")" = 200 ] && break
  sleep 2
done
check "API ayakta" 200 "$(status "$api/health")"

token=$(curl -sf "$api/api/auth/register" -H 'Content-Type: application/json' \
  -d "{\"fullName\":\"Smoke Test\",\"email\":\"smoke$id@test.local\",\"password\":\"smoke-$id\"}" | jq -r .accessToken)
product=$(curl -sf "$api/api/products" | jq '[.[] | select(.stock > 0)][0].id')
order=$(curl -sf "$api/api/orders" -H "Authorization: Bearer $token" -H 'Content-Type: application/json' \
  -d "{\"customerEmail\":\"smoke$id@test.local\",\"items\":[{\"productId\":$product,\"quantity\":1}],
       \"shippingAddress\":{\"fullName\":\"Smoke Test\",\"phone\":\"05321234567\",\"city\":\"İstanbul\",\"district\":\"Kadıköy\",\"addressLine\":\"Moda Cad. No: 1\"}}" | jq .id)

check "siparişi sahibi görür" 200 "$(status "$api/api/orders/$order" -H "Authorization: Bearer $token")"
check "siparişi yabancı göremez" 404 "$(status "$api/api/orders/$order")"

pay() {
  curl -s "$api/api/orders/$order/payments" -H "Authorization: Bearer $token" -H 'Content-Type: application/json' \
    -H "Idempotency-Key: smoke-$id" \
    -d '{"cardHolderName":"Smoke Test","cardNumber":"5528790000000008","expireMonth":"12","expireYear":"2099","cvc":"123"}'
}
first=$(pay)
second=$(pay)
check "ödeme alındı" Paid "$(jq -r .orderStatus <<<"$first")"
check "aynı istek ikinci kez para çekmez" true "$(jq .isReplay <<<"$second")"
check "ikisi de aynı ödeme" "$(jq -r .providerPaymentId <<<"$first")" "$(jq -r .providerPaymentId <<<"$second")"

stock() { curl -sf "$api/api/products/$product" | jq .stock; }
before=$(stock)
cancelled=$(curl -s "$api/api/orders/$order/cancel" -H "Authorization: Bearer $token" -H 'Content-Type: application/json' -d '{}')
check "ödenmiş sipariş iptal edilir" Cancelled "$(jq -r .status <<<"$cancelled")"
check "para iadesi tamamlandı" false "$(jq .isRefundPending <<<"$cancelled")"
check "stok geri eklendi" "$((before + 1))" "$(stock)"
