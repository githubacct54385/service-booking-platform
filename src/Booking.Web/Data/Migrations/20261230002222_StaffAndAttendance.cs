using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Booking.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class StaffAndAttendance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "StaffId",
                table: "Slots",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<bool>(
                name: "Attended",
                table: "Appointments",
                type: "boolean",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Staff",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Removed = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Staff", x => x.Id);
                });

            // Times that existed before go to a first person, whom the owner can rename. A new shop
            // starts with the same one. Times may now overlap only when they belong to different people.
            migrationBuilder.Sql("""
                INSERT INTO "Staff" ("Name", "Removed") VALUES ('Barber', FALSE);
                UPDATE "Slots" SET "StaffId" = (SELECT "Id" FROM "Staff");

                ALTER TABLE "Slots" DROP CONSTRAINT "EX_Slots_NoOverlap";
                ALTER TABLE "Slots" ADD CONSTRAINT "EX_Slots_NoOverlap"
                    EXCLUDE USING gist (int4range("StaffId", "StaffId", '[]') WITH &&, tstzrange("StartsAt", "EndsAt") WITH &&)
                    WHERE ("RemovedAt" IS NULL);
                """);

            migrationBuilder.CreateIndex(
                name: "IX_Slots_StaffId",
                table: "Slots",
                column: "StaffId");

            migrationBuilder.AddForeignKey(
                name: "FK_Slots_Staff_StaffId",
                table: "Slots",
                column: "StaffId",
                principalTable: "Staff",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Fails if two people have times that overlap, which one shared calendar can't hold.
            migrationBuilder.Sql("""
                ALTER TABLE "Slots" DROP CONSTRAINT "EX_Slots_NoOverlap";
                ALTER TABLE "Slots" ADD CONSTRAINT "EX_Slots_NoOverlap"
                    EXCLUDE USING gist (tstzrange("StartsAt", "EndsAt") WITH &&) WHERE ("RemovedAt" IS NULL);
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_Slots_Staff_StaffId",
                table: "Slots");

            migrationBuilder.DropTable(
                name: "Staff");

            migrationBuilder.DropIndex(
                name: "IX_Slots_StaffId",
                table: "Slots");

            migrationBuilder.DropColumn(
                name: "StaffId",
                table: "Slots");

            migrationBuilder.DropColumn(
                name: "Attended",
                table: "Appointments");
        }
    }
}
