using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrderPay.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class ProductCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "Products",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: false,
                defaultValue: "Genel");

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "Products",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "ImageUrl",
                table: "Products",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            // İlk sürümün örnek ürünleri yeni vitrinde boş görünmesin.
            // EXEC: kolonlar aynı script içinde yeni eklendiği için UPDATE ayrı derlenmeli.
            FillDemoProduct(migrationBuilder, "Mekanik Klavye", "Klavye",
                "Mekanik tuşlu, tam boy masaüstü klavye. Uzun yazım seansları için net ve dengeli tuş hissi.");
            FillDemoProduct(migrationBuilder, "Kablosuz Mouse", "Mouse",
                "Kablosuz bağlantılı, günlük kullanım ve ofis için hafif mouse.");
            FillDemoProduct(migrationBuilder, "27\" Monitör", "Monitör",
                "27 inç ekranlı masaüstü monitör. Kod, tablo ve tarayıcıyı yan yana açmak için geniş çalışma alanı.");
            FillDemoProduct(migrationBuilder, "USB-C Hub", "Aksesuar",
                "Tek USB-C girişinden birden fazla cihaz bağlamak için çoklayıcı.");
        }

        private static void FillDemoProduct(MigrationBuilder migrationBuilder, string name, string category, string description)
        {
            var update = $"UPDATE Products SET Category = N'{category}', Description = N'{description}' WHERE Name = N'{name}'";
            migrationBuilder.Sql($"EXEC(N'{update.Replace("'", "''")}')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Category",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "Products");

            migrationBuilder.DropColumn(
                name: "ImageUrl",
                table: "Products");
        }
    }
}
