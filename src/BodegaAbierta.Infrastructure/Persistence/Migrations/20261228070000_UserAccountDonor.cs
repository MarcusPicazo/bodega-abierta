using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BodegaAbierta.Infrastructure.Persistence.Migrations
{
    /// <summary>Links a Donor-role user to the donor whose donations they see in the donor portal (optional).</summary>
    public partial class UserAccountDonor : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DonorId",
                table: "UserAccounts",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_UserAccounts_DonorId",
                table: "UserAccounts",
                column: "DonorId");

            migrationBuilder.AddForeignKey(
                name: "FK_UserAccounts_Donors_DonorId",
                table: "UserAccounts",
                column: "DonorId",
                principalTable: "Donors",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_UserAccounts_Donors_DonorId",
                table: "UserAccounts");

            migrationBuilder.DropIndex(
                name: "IX_UserAccounts_DonorId",
                table: "UserAccounts");

            migrationBuilder.DropColumn(
                name: "DonorId",
                table: "UserAccounts");
        }
    }
}
