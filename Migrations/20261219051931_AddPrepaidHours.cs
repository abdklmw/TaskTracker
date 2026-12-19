using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskTracker.Migrations
{
    /// <inheritdoc />
    public partial class AddPrepaidHours : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "UsePrepaidHours",
                table: "TimeEntries",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "DefaultPrepaidPackHours",
                table: "Clients",
                type: "decimal(18,2)",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TrackPrepaidHours",
                table: "Clients",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "PrepaidHourPacks",
                columns: table => new
                {
                    PrepaidHourPackID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClientID = table.Column<int>(type: "int", nullable: false),
                    PurchaseDate = table.Column<DateTime>(type: "date", nullable: false),
                    HoursPurchased = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Rate = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    InvoiceID = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrepaidHourPacks", x => x.PrepaidHourPackID);
                    table.ForeignKey(
                        name: "FK_PrepaidHourPacks_Clients_ClientID",
                        column: x => x.ClientID,
                        principalTable: "Clients",
                        principalColumn: "ClientID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PrepaidHourPacks_Invoices_InvoiceID",
                        column: x => x.InvoiceID,
                        principalTable: "Invoices",
                        principalColumn: "InvoiceID");
                });

            migrationBuilder.CreateTable(
                name: "PrepaidStatements",
                columns: table => new
                {
                    PrepaidStatementID = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ClientID = table.Column<int>(type: "int", nullable: false),
                    StartDate = table.Column<DateTime>(type: "date", nullable: false),
                    EndDate = table.Column<DateTime>(type: "date", nullable: false),
                    OpeningBalance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    HoursAdded = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    HoursUsed = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    ClosingBalance = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    SentDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    CreatedDate = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrepaidStatements", x => x.PrepaidStatementID);
                    table.ForeignKey(
                        name: "FK_PrepaidStatements_Clients_ClientID",
                        column: x => x.ClientID,
                        principalTable: "Clients",
                        principalColumn: "ClientID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrepaidHourPacks_ClientID_PurchaseDate",
                table: "PrepaidHourPacks",
                columns: new[] { "ClientID", "PurchaseDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PrepaidHourPacks_InvoiceID",
                table: "PrepaidHourPacks",
                column: "InvoiceID");

            migrationBuilder.CreateIndex(
                name: "IX_PrepaidStatements_ClientID_EndDate",
                table: "PrepaidStatements",
                columns: new[] { "ClientID", "EndDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrepaidHourPacks");

            migrationBuilder.DropTable(
                name: "PrepaidStatements");

            migrationBuilder.DropColumn(
                name: "UsePrepaidHours",
                table: "TimeEntries");

            migrationBuilder.DropColumn(
                name: "DefaultPrepaidPackHours",
                table: "Clients");

            migrationBuilder.DropColumn(
                name: "TrackPrepaidHours",
                table: "Clients");
        }
    }
}
