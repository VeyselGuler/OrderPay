using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace OrderPay.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class EmailVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Şifre sıfırlama tablosu e-posta doğrulamayı da taşıyacak şekilde genelleşti. Tablo silinip
            // açılmıyor, yeniden adlandırılıyor: o an geçerli olan sıfırlama bağlantıları çalışmaya devam eder.
            migrationBuilder.DropForeignKey(name: "FK_PasswordResetTokens_Users_UserId", table: "PasswordResetTokens");
            migrationBuilder.DropPrimaryKey(name: "PK_PasswordResetTokens", table: "PasswordResetTokens");
            migrationBuilder.DropIndex(name: "IX_PasswordResetTokens_UserId", table: "PasswordResetTokens");
            migrationBuilder.RenameTable(name: "PasswordResetTokens", newName: "UserTokens");
            migrationBuilder.RenameIndex(name: "IX_PasswordResetTokens_TokenHash", table: "UserTokens", newName: "IX_UserTokens_TokenHash");

            migrationBuilder.AddColumn<int>(
                name: "Purpose",
                table: "UserTokens",
                type: "int",
                nullable: false,
                defaultValue: 1); // mevcut kayıtların hepsi şifre sıfırlama

            migrationBuilder.AddPrimaryKey(name: "PK_UserTokens", table: "UserTokens", column: "Id");
            migrationBuilder.CreateIndex(
                name: "IX_UserTokens_UserId_Purpose",
                table: "UserTokens",
                columns: new[] { "UserId", "Purpose" });
            migrationBuilder.AddForeignKey(
                name: "FK_UserTokens_Users_UserId",
                table: "UserTokens",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddColumn<DateTime>(
                name: "EmailVerifiedAt",
                table: "Users",
                type: "datetime2",
                nullable: true);

            // Admin hesabını ayarlardan biz açtık; adresi doğrulanmış sayılır. Müşteriler bağlantıyla doğrular.
            migrationBuilder.Sql("UPDATE Users SET EmailVerifiedAt = CreatedAt WHERE Role = 'Admin'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "EmailVerifiedAt", table: "Users");
            migrationBuilder.Sql("DELETE FROM UserTokens WHERE Purpose <> 1");

            migrationBuilder.DropForeignKey(name: "FK_UserTokens_Users_UserId", table: "UserTokens");
            migrationBuilder.DropPrimaryKey(name: "PK_UserTokens", table: "UserTokens");
            migrationBuilder.DropIndex(name: "IX_UserTokens_UserId_Purpose", table: "UserTokens");
            migrationBuilder.DropColumn(name: "Purpose", table: "UserTokens");
            migrationBuilder.RenameTable(name: "UserTokens", newName: "PasswordResetTokens");
            migrationBuilder.RenameIndex(name: "IX_UserTokens_TokenHash", table: "PasswordResetTokens", newName: "IX_PasswordResetTokens_TokenHash");

            migrationBuilder.AddPrimaryKey(name: "PK_PasswordResetTokens", table: "PasswordResetTokens", column: "Id");
            migrationBuilder.CreateIndex(name: "IX_PasswordResetTokens_UserId", table: "PasswordResetTokens", column: "UserId");
            migrationBuilder.AddForeignKey(
                name: "FK_PasswordResetTokens_Users_UserId",
                table: "PasswordResetTokens",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
