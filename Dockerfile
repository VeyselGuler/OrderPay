FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src
COPY OrderPay.sln .
COPY src/OrderPay.Core/OrderPay.Core.csproj src/OrderPay.Core/
COPY src/OrderPay.Infrastructure/OrderPay.Infrastructure.csproj src/OrderPay.Infrastructure/
COPY src/OrderPay.Api/OrderPay.Api.csproj src/OrderPay.Api/
RUN dotnet restore src/OrderPay.Api/OrderPay.Api.csproj
COPY src/ src/
RUN dotnet publish src/OrderPay.Api/OrderPay.Api.csproj -c Release -o /app --no-restore

FROM mcr.microsoft.com/dotnet/aspnet:8.0
WORKDIR /app
COPY --from=build /app .
ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
ENTRYPOINT ["dotnet", "OrderPay.Api.dll"]
