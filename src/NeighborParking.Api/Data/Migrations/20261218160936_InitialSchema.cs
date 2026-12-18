using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeighborParking.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    full_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    normalized_email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: false),
                    password_hash = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    phone = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    vehicle_name = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    license_plate = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "communities",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    code = table.Column<string>(type: "character varying(12)", maxLength: 12, nullable: false),
                    description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    owner_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    grid_rows = table.Column<int>(type: "integer", nullable: false),
                    grid_cols = table.Column<int>(type: "integer", nullable: false),
                    layout_json = table.Column<string>(type: "jsonb", nullable: false),
                    layout_version = table.Column<int>(type: "integer", nullable: false),
                    map_version = table.Column<long>(type: "bigint", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    archived_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_communities", x => x.id);
                    table.CheckConstraint("ck_communities_grid_cols", "grid_cols BETWEEN 1 AND 50");
                    table.CheckConstraint("ck_communities_grid_rows", "grid_rows BETWEEN 1 AND 50");
                    table.CheckConstraint("ck_communities_layout_version", "layout_version >= 1");
                    table.CheckConstraint("ck_communities_status", "status IN ('ACTIVE', 'ARCHIVED')");
                    table.ForeignKey(
                        name: "fk_communities_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "sessions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    token_hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    last_seen_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    user_agent = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ip_address = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_sessions", x => x.id);
                    table.ForeignKey(
                        name: "fk_sessions_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "audit_logs",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    community_id = table.Column<Guid>(type: "uuid", nullable: true),
                    actor_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    action = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    target_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_slot_id = table.Column<Guid>(type: "uuid", nullable: true),
                    target_occupancy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    metadata_json = table.Column<string>(type: "jsonb", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_audit_logs", x => x.id);
                    table.ForeignKey(
                        name: "fk_audit_logs_communities_community_id",
                        column: x => x.community_id,
                        principalTable: "communities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_audit_logs_users_actor_user_id",
                        column: x => x.actor_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "community_memberships",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    community_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    role = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    requested_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    decided_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    decided_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    status_reason = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_community_memberships", x => x.id);
                    table.CheckConstraint("ck_memberships_role", "role IN ('OWNER', 'ADMIN', 'MEMBER')");
                    table.CheckConstraint("ck_memberships_status", "status IN ('PENDING', 'APPROVED', 'REJECTED', 'BANNED', 'LEFT', 'REMOVED')");
                    table.ForeignKey(
                        name: "fk_community_memberships_communities_community_id",
                        column: x => x.community_id,
                        principalTable: "communities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_community_memberships_users_decided_by_user_id",
                        column: x => x.decided_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_community_memberships_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "occupancies",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    community_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parking_slot_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    slot_name_snapshot = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    vehicle_name_snapshot = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    license_plate_snapshot = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    check_in_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: false),
                    checked_in_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    checked_in_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    checked_out_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    checked_out_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    checkout_type = table.Column<string>(type: "character varying(24)", maxLength: 24, nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_occupancies", x => x.id);
                    table.CheckConstraint("ck_occupancies_check_in_type", "check_in_type IN ('SELF', 'ADMIN_FORCE')");
                    table.CheckConstraint("ck_occupancies_checkout_fields", "(checked_out_at IS NULL AND checked_out_by_user_id IS NULL AND checkout_type IS NULL) OR (checked_out_at IS NOT NULL AND checked_out_by_user_id IS NOT NULL AND checkout_type IS NOT NULL)");
                    table.CheckConstraint("ck_occupancies_checkout_type", "checkout_type IS NULL OR checkout_type IN ('SELF', 'ADMIN_FORCE', 'MEMBER_REMOVAL', 'COMMUNITY_ARCHIVED')");
                    table.ForeignKey(
                        name: "fk_occupancies_communities_community_id",
                        column: x => x.community_id,
                        principalTable: "communities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_occupancies_users_checked_in_by_user_id",
                        column: x => x.checked_in_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_occupancies_users_checked_out_by_user_id",
                        column: x => x.checked_out_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_occupancies_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "parking_slots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    community_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    normalized_name = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    row_idx = table.Column<int>(type: "integer", nullable: false),
                    col_idx = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    occupied_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    active_occupancy_id = table.Column<Guid>(type: "uuid", nullable: true),
                    archived_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_parking_slots", x => x.id);
                    table.CheckConstraint("ck_slots_archived_available", "archived_at IS NULL OR status = 'AVAILABLE'");
                    table.CheckConstraint("ck_slots_col", "col_idx >= 0 AND col_idx < 50");
                    table.CheckConstraint("ck_slots_occupancy_consistent", "(status = 'AVAILABLE' AND occupied_by_user_id IS NULL AND active_occupancy_id IS NULL) OR (status = 'OCCUPIED' AND occupied_by_user_id IS NOT NULL AND active_occupancy_id IS NOT NULL)");
                    table.CheckConstraint("ck_slots_row", "row_idx >= 0 AND row_idx < 50");
                    table.CheckConstraint("ck_slots_status", "status IN ('AVAILABLE', 'OCCUPIED')");
                    table.ForeignKey(
                        name: "fk_parking_slots_communities_community_id",
                        column: x => x.community_id,
                        principalTable: "communities",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_parking_slots_occupancies_active_occupancy_id",
                        column: x => x.active_occupancy_id,
                        principalTable: "occupancies",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_parking_slots_users_occupied_by_user_id",
                        column: x => x.occupied_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_actor_user_id_created_at",
                table: "audit_logs",
                columns: new[] { "actor_user_id", "created_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_audit_logs_community_id_created_at",
                table: "audit_logs",
                columns: new[] { "community_id", "created_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_communities_code",
                table: "communities",
                column: "code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_communities_name",
                table: "communities",
                column: "name");

            migrationBuilder.CreateIndex(
                name: "ix_communities_owner_user_id",
                table: "communities",
                column: "owner_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_community_memberships_community_id_status",
                table: "community_memberships",
                columns: new[] { "community_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ix_community_memberships_community_id_user_id",
                table: "community_memberships",
                columns: new[] { "community_id", "user_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_community_memberships_decided_by_user_id",
                table: "community_memberships",
                column: "decided_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_community_memberships_user_id_status",
                table: "community_memberships",
                columns: new[] { "user_id", "status" });

            migrationBuilder.CreateIndex(
                name: "ux_memberships_one_owner",
                table: "community_memberships",
                column: "community_id",
                unique: true,
                filter: "role = 'OWNER' AND status = 'APPROVED'");

            migrationBuilder.CreateIndex(
                name: "ix_occupancies_checked_in_by_user_id",
                table: "occupancies",
                column: "checked_in_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_occupancies_checked_out_by_user_id",
                table: "occupancies",
                column: "checked_out_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_occupancies_community_id_checked_in_at",
                table: "occupancies",
                columns: new[] { "community_id", "checked_in_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ix_occupancies_user_id_checked_in_at",
                table: "occupancies",
                columns: new[] { "user_id", "checked_in_at" },
                descending: new[] { false, true });

            migrationBuilder.CreateIndex(
                name: "ux_occupancies_active_slot",
                table: "occupancies",
                column: "parking_slot_id",
                unique: true,
                filter: "checked_out_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_occupancies_active_user",
                table: "occupancies",
                columns: new[] { "community_id", "user_id" },
                unique: true,
                filter: "checked_out_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_parking_slots_active_occupancy_id",
                table: "parking_slots",
                column: "active_occupancy_id");

            migrationBuilder.CreateIndex(
                name: "ix_parking_slots_occupied_by_user_id",
                table: "parking_slots",
                column: "occupied_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ux_slots_active_name",
                table: "parking_slots",
                columns: new[] { "community_id", "normalized_name" },
                unique: true,
                filter: "archived_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_slots_active_position",
                table: "parking_slots",
                columns: new[] { "community_id", "row_idx", "col_idx" },
                unique: true,
                filter: "archived_at IS NULL");

            migrationBuilder.CreateIndex(
                name: "ix_sessions_expires_at",
                table: "sessions",
                column: "expires_at");

            migrationBuilder.CreateIndex(
                name: "ix_sessions_token_hash",
                table: "sessions",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_sessions_user_id",
                table: "sessions",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_users_normalized_email",
                table: "users",
                column: "normalized_email",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "fk_occupancies_parking_slots_parking_slot_id",
                table: "occupancies",
                column: "parking_slot_id",
                principalTable: "parking_slots",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_occupancies_communities_community_id",
                table: "occupancies");

            migrationBuilder.DropForeignKey(
                name: "fk_parking_slots_communities_community_id",
                table: "parking_slots");

            migrationBuilder.DropForeignKey(
                name: "fk_occupancies_users_checked_in_by_user_id",
                table: "occupancies");

            migrationBuilder.DropForeignKey(
                name: "fk_occupancies_users_checked_out_by_user_id",
                table: "occupancies");

            migrationBuilder.DropForeignKey(
                name: "fk_occupancies_users_user_id",
                table: "occupancies");

            migrationBuilder.DropForeignKey(
                name: "fk_parking_slots_users_occupied_by_user_id",
                table: "parking_slots");

            migrationBuilder.DropForeignKey(
                name: "fk_occupancies_parking_slots_parking_slot_id",
                table: "occupancies");

            migrationBuilder.DropTable(
                name: "audit_logs");

            migrationBuilder.DropTable(
                name: "community_memberships");

            migrationBuilder.DropTable(
                name: "sessions");

            migrationBuilder.DropTable(
                name: "communities");

            migrationBuilder.DropTable(
                name: "users");

            migrationBuilder.DropTable(
                name: "parking_slots");

            migrationBuilder.DropTable(
                name: "occupancies");
        }
    }
}
