using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Booking.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class MultiBusiness : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AppointmentEvents_Appointments_AppointmentId",
                table: "AppointmentEvents");

            migrationBuilder.DropForeignKey(
                name: "FK_Appointments_Slots_SlotId",
                table: "Appointments");

            migrationBuilder.DropForeignKey(
                name: "FK_Slots_Services_ServiceId",
                table: "Slots");

            migrationBuilder.DropForeignKey(
                name: "FK_Slots_Staff_StaffId",
                table: "Slots");

            migrationBuilder.DropIndex(
                name: "IX_Slots_ServiceId",
                table: "Slots");

            migrationBuilder.DropIndex(
                name: "IX_Slots_StaffId",
                table: "Slots");

            migrationBuilder.DropIndex(
                name: "IX_AppointmentEvents_AppointmentId",
                table: "AppointmentEvents");

            migrationBuilder.AddColumn<int>(
                name: "BusinessId",
                table: "Staff",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "BusinessId",
                table: "Slots",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "BusinessId",
                table: "ShopSettings",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "BusinessId",
                table: "Services",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "BusinessId",
                table: "AspNetUsers",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsAdmin",
                table: "AspNetUsers",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemovedAt",
                table: "AspNetUsers",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BusinessId",
                table: "Appointments",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "BusinessId",
                table: "AppointmentEvents",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Staff_BusinessId_Id",
                table: "Staff",
                columns: new[] { "BusinessId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Slots_BusinessId_Id",
                table: "Slots",
                columns: new[] { "BusinessId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Services_BusinessId_Id",
                table: "Services",
                columns: new[] { "BusinessId", "Id" });

            migrationBuilder.AddUniqueConstraint(
                name: "AK_Appointments_BusinessId_Id",
                table: "Appointments",
                columns: new[] { "BusinessId", "Id" });

            migrationBuilder.CreateTable(
                name: "Businesses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Slug = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Name = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Paused = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Businesses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AuditEntries",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BusinessId = table.Column<int>(type: "integer", nullable: false),
                    At = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Who = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    Action = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuditEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuditEntries_Businesses_BusinessId",
                        column: x => x.BusinessId,
                        principalTable: "Businesses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Invites",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    BusinessId = table.Column<int>(type: "integer", nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Invites", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Invites_Businesses_BusinessId",
                        column: x => x.BusinessId,
                        principalTable: "Businesses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Slots_BusinessId_ServiceId",
                table: "Slots",
                columns: new[] { "BusinessId", "ServiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_Slots_BusinessId_StaffId",
                table: "Slots",
                columns: new[] { "BusinessId", "StaffId" });

            migrationBuilder.CreateIndex(
                name: "IX_ShopSettings_BusinessId",
                table: "ShopSettings",
                column: "BusinessId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUsers_BusinessId",
                table: "AspNetUsers",
                column: "BusinessId",
                unique: true,
                filter: "\"RemovedAt\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Appointments_BusinessId_SlotId",
                table: "Appointments",
                columns: new[] { "BusinessId", "SlotId" });

            migrationBuilder.CreateIndex(
                name: "IX_AppointmentEvents_BusinessId_AppointmentId",
                table: "AppointmentEvents",
                columns: new[] { "BusinessId", "AppointmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_AuditEntries_BusinessId",
                table: "AuditEntries",
                column: "BusinessId");

            migrationBuilder.CreateIndex(
                name: "IX_Businesses_Slug",
                table: "Businesses",
                column: "Slug",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Invites_BusinessId",
                table: "Invites",
                column: "BusinessId");

            migrationBuilder.CreateIndex(
                name: "IX_Invites_TokenHash",
                table: "Invites",
                column: "TokenHash",
                unique: true);

            // Everything that was there before goes to a first business. Its name and time zone come
            // from settings, which a migration can't read, so the app fills them in at startup.
            migrationBuilder.Sql("""
                INSERT INTO "Businesses" ("Slug", "Name", "TimeZone", "Paused") VALUES ('shop', '', '', FALSE);

                UPDATE "Services" SET "BusinessId" = (SELECT "Id" FROM "Businesses");
                UPDATE "Staff" SET "BusinessId" = (SELECT "Id" FROM "Businesses");
                UPDATE "Slots" SET "BusinessId" = (SELECT "Id" FROM "Businesses");
                UPDATE "Appointments" SET "BusinessId" = (SELECT "Id" FROM "Businesses");
                UPDATE "AppointmentEvents" SET "BusinessId" = (SELECT "Id" FROM "Businesses");
                UPDATE "ShopSettings" SET "BusinessId" = (SELECT "Id" FROM "Businesses");
                UPDATE "AspNetUsers" SET "BusinessId" = (SELECT "Id" FROM "Businesses");

                ALTER TABLE "Services" ALTER COLUMN "BusinessId" DROP DEFAULT;
                ALTER TABLE "Staff" ALTER COLUMN "BusinessId" DROP DEFAULT;
                ALTER TABLE "Slots" ALTER COLUMN "BusinessId" DROP DEFAULT;
                ALTER TABLE "Appointments" ALTER COLUMN "BusinessId" DROP DEFAULT;
                ALTER TABLE "AppointmentEvents" ALTER COLUMN "BusinessId" DROP DEFAULT;
                ALTER TABLE "ShopSettings" ALTER COLUMN "BusinessId" DROP DEFAULT;

                -- The one row of settings was saved with a chosen id, which the sequence doesn't know about.
                SELECT setval(pg_get_serial_sequence('"ShopSettings"', 'Id'), COALESCE(max("Id"), 0) + 1, false) FROM "ShopSettings";
                """);

            migrationBuilder.AddForeignKey(
                name: "FK_AppointmentEvents_Appointments_BusinessId_AppointmentId",
                table: "AppointmentEvents",
                columns: new[] { "BusinessId", "AppointmentId" },
                principalTable: "Appointments",
                principalColumns: new[] { "BusinessId", "Id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Appointments_Slots_BusinessId_SlotId",
                table: "Appointments",
                columns: new[] { "BusinessId", "SlotId" },
                principalTable: "Slots",
                principalColumns: new[] { "BusinessId", "Id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_AspNetUsers_Businesses_BusinessId",
                table: "AspNetUsers",
                column: "BusinessId",
                principalTable: "Businesses",
                principalColumn: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_Services_Businesses_BusinessId",
                table: "Services",
                column: "BusinessId",
                principalTable: "Businesses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_ShopSettings_Businesses_BusinessId",
                table: "ShopSettings",
                column: "BusinessId",
                principalTable: "Businesses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Slots_Services_BusinessId_ServiceId",
                table: "Slots",
                columns: new[] { "BusinessId", "ServiceId" },
                principalTable: "Services",
                principalColumns: new[] { "BusinessId", "Id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Slots_Staff_BusinessId_StaffId",
                table: "Slots",
                columns: new[] { "BusinessId", "StaffId" },
                principalTable: "Staff",
                principalColumns: new[] { "BusinessId", "Id" },
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Staff_Businesses_BusinessId",
                table: "Staff",
                column: "BusinessId",
                principalTable: "Businesses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            // Row-level security: whoever connects, other than the tables' owner, sees only the business
            // named on the connection, and nothing if none is named. An admin may look at a business's
            // setup but not change it, and never sees its appointments.
            migrationBuilder.Sql("""
                CREATE FUNCTION current_business_id() RETURNS integer LANGUAGE sql STABLE
                    AS $$ SELECT NULLIF(current_setting('app.business_id', true), '')::integer $$;
                CREATE FUNCTION viewing_as_admin() RETURNS boolean LANGUAGE sql STABLE
                    AS $$ SELECT COALESCE(current_setting('app.admin', true), '') = 'on' $$;

                DO $$
                DECLARE name text;
                BEGIN
                    FOREACH name IN ARRAY ARRAY['Services', 'Staff', 'Slots', 'ShopSettings'] LOOP
                        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', name);
                        EXECUTE format('CREATE POLICY business_reads ON %I FOR SELECT USING ("BusinessId" = current_business_id())', name);
                        EXECUTE format('CREATE POLICY business_writes ON %I USING ("BusinessId" = current_business_id() AND NOT viewing_as_admin()) WITH CHECK ("BusinessId" = current_business_id() AND NOT viewing_as_admin())', name);
                    END LOOP;
                    FOREACH name IN ARRAY ARRAY['Appointments', 'AppointmentEvents'] LOOP
                        EXECUTE format('ALTER TABLE %I ENABLE ROW LEVEL SECURITY', name);
                        EXECUTE format('CREATE POLICY business_only ON %I USING ("BusinessId" = current_business_id() AND NOT viewing_as_admin()) WITH CHECK ("BusinessId" = current_business_id() AND NOT viewing_as_admin())', name);
                    END LOOP;
                END $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // Fails if there is more than one business, whose rows can't be told apart afterwards.
            migrationBuilder.Sql("""
                DO $$
                DECLARE name text;
                BEGIN
                    IF (SELECT count(*) FROM "Businesses") > 1 THEN
                        RAISE EXCEPTION 'There is more than one business.';
                    END IF;
                    FOREACH name IN ARRAY ARRAY['Services', 'Staff', 'Slots', 'ShopSettings', 'Appointments', 'AppointmentEvents'] LOOP
                        EXECUTE format('DROP POLICY IF EXISTS business_reads ON %I', name);
                        EXECUTE format('DROP POLICY IF EXISTS business_writes ON %I', name);
                        EXECUTE format('DROP POLICY IF EXISTS business_only ON %I', name);
                        EXECUTE format('ALTER TABLE %I DISABLE ROW LEVEL SECURITY', name);
                    END LOOP;
                END $$;
                DROP FUNCTION current_business_id();
                DROP FUNCTION viewing_as_admin();
                """);

            migrationBuilder.DropForeignKey(
                name: "FK_AppointmentEvents_Appointments_BusinessId_AppointmentId",
                table: "AppointmentEvents");

            migrationBuilder.DropForeignKey(
                name: "FK_Appointments_Slots_BusinessId_SlotId",
                table: "Appointments");

            migrationBuilder.DropForeignKey(
                name: "FK_AspNetUsers_Businesses_BusinessId",
                table: "AspNetUsers");

            migrationBuilder.DropForeignKey(
                name: "FK_Services_Businesses_BusinessId",
                table: "Services");

            migrationBuilder.DropForeignKey(
                name: "FK_ShopSettings_Businesses_BusinessId",
                table: "ShopSettings");

            migrationBuilder.DropForeignKey(
                name: "FK_Slots_Services_BusinessId_ServiceId",
                table: "Slots");

            migrationBuilder.DropForeignKey(
                name: "FK_Slots_Staff_BusinessId_StaffId",
                table: "Slots");

            migrationBuilder.DropForeignKey(
                name: "FK_Staff_Businesses_BusinessId",
                table: "Staff");

            migrationBuilder.DropTable(
                name: "AuditEntries");

            migrationBuilder.DropTable(
                name: "Invites");

            migrationBuilder.DropTable(
                name: "Businesses");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Staff_BusinessId_Id",
                table: "Staff");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Slots_BusinessId_Id",
                table: "Slots");

            migrationBuilder.DropIndex(
                name: "IX_Slots_BusinessId_ServiceId",
                table: "Slots");

            migrationBuilder.DropIndex(
                name: "IX_Slots_BusinessId_StaffId",
                table: "Slots");

            migrationBuilder.DropIndex(
                name: "IX_ShopSettings_BusinessId",
                table: "ShopSettings");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Services_BusinessId_Id",
                table: "Services");

            migrationBuilder.DropIndex(
                name: "IX_AspNetUsers_BusinessId",
                table: "AspNetUsers");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_Appointments_BusinessId_Id",
                table: "Appointments");

            migrationBuilder.DropIndex(
                name: "IX_Appointments_BusinessId_SlotId",
                table: "Appointments");

            migrationBuilder.DropIndex(
                name: "IX_AppointmentEvents_BusinessId_AppointmentId",
                table: "AppointmentEvents");

            migrationBuilder.DropColumn(
                name: "BusinessId",
                table: "Staff");

            migrationBuilder.DropColumn(
                name: "BusinessId",
                table: "Slots");

            migrationBuilder.DropColumn(
                name: "BusinessId",
                table: "ShopSettings");

            migrationBuilder.DropColumn(
                name: "BusinessId",
                table: "Services");

            migrationBuilder.DropColumn(
                name: "BusinessId",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "IsAdmin",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "RemovedAt",
                table: "AspNetUsers");

            migrationBuilder.DropColumn(
                name: "BusinessId",
                table: "Appointments");

            migrationBuilder.DropColumn(
                name: "BusinessId",
                table: "AppointmentEvents");

            migrationBuilder.CreateIndex(
                name: "IX_Slots_ServiceId",
                table: "Slots",
                column: "ServiceId");

            migrationBuilder.CreateIndex(
                name: "IX_Slots_StaffId",
                table: "Slots",
                column: "StaffId");

            migrationBuilder.CreateIndex(
                name: "IX_AppointmentEvents_AppointmentId",
                table: "AppointmentEvents",
                column: "AppointmentId");

            migrationBuilder.AddForeignKey(
                name: "FK_AppointmentEvents_Appointments_AppointmentId",
                table: "AppointmentEvents",
                column: "AppointmentId",
                principalTable: "Appointments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Appointments_Slots_SlotId",
                table: "Appointments",
                column: "SlotId",
                principalTable: "Slots",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Slots_Services_ServiceId",
                table: "Slots",
                column: "ServiceId",
                principalTable: "Services",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_Slots_Staff_StaffId",
                table: "Slots",
                column: "StaffId",
                principalTable: "Staff",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
