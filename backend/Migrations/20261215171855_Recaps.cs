using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TeamleadsBackend.Migrations
{
    /// <summary>
    /// «Итоги»: per-member recap payloads (uploaded from 2026/scripts/recaps.py through
    /// PUT /api/admin/recaps/{year}), the random per-card ids of each recap, the community
    /// block per year, the hashed browser link tokens /itogi hands out, and the `/itogi off`
    /// opt-outs. Payloads, cards and tokens are purged at the end of January; opt-outs are kept.
    /// </summary>
    public partial class Recaps : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RecapCommunities",
                columns: table => new
                {
                    Year = table.Column<int>(type: "integer", nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecapCommunities", x => x.Year);
                });

            migrationBuilder.CreateTable(
                name: "RecapLinkTokens",
                columns: table => new
                {
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UserTgId = table.Column<long>(type: "bigint", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecapLinkTokens", x => x.TokenHash);
                });

            migrationBuilder.CreateTable(
                name: "RecapOptOuts",
                columns: table => new
                {
                    UserTgId = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecapOptOuts", x => x.UserTgId);
                });

            migrationBuilder.CreateTable(
                name: "Recaps",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Year = table.Column<int>(type: "integer", nullable: false),
                    UserTgId = table.Column<long>(type: "bigint", nullable: false),
                    Payload = table.Column<string>(type: "jsonb", nullable: false),
                    ShareId = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    PublicCards = table.Column<string>(type: "jsonb", nullable: false, defaultValueSql: "'[]'::jsonb"),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Recaps", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RecapCards",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    RecapId = table.Column<long>(type: "bigint", nullable: false),
                    Type = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RecapCards", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RecapCards_Recaps_RecapId",
                        column: x => x.RecapId,
                        principalTable: "Recaps",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RecapCards_RecapId_Type",
                table: "RecapCards",
                columns: new[] { "RecapId", "Type" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RecapLinkTokens_UserTgId",
                table: "RecapLinkTokens",
                column: "UserTgId");

            migrationBuilder.CreateIndex(
                name: "IX_Recaps_ShareId",
                table: "Recaps",
                column: "ShareId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Recaps_Year_UserTgId",
                table: "Recaps",
                columns: new[] { "Year", "UserTgId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RecapCards");

            migrationBuilder.DropTable(
                name: "RecapCommunities");

            migrationBuilder.DropTable(
                name: "RecapLinkTokens");

            migrationBuilder.DropTable(
                name: "RecapOptOuts");

            migrationBuilder.DropTable(
                name: "Recaps");
        }
    }
}
