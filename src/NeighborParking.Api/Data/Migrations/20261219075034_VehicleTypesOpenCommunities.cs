using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NeighborParking.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class VehicleTypesOpenCommunities : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "vehicle_type",
                table: "users",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "CAR");

            migrationBuilder.AddColumn<string>(
                name: "vehicle_type_snapshot",
                table: "occupancies",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "CAR");

            migrationBuilder.AddColumn<bool>(
                name: "is_sample",
                table: "communities",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "join_policy",
                table: "communities",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "APPROVAL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_users_vehicle_type",
                table: "users",
                sql: "vehicle_type IN ('CAR', 'SUV', 'MICROBUS', 'MOTORCYCLE', 'BICYCLE', 'CNG', 'TRUCK')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_occupancies_vehicle_type",
                table: "occupancies",
                sql: "vehicle_type_snapshot IN ('CAR', 'SUV', 'MICROBUS', 'MOTORCYCLE', 'BICYCLE', 'CNG', 'TRUCK')");

            migrationBuilder.AddCheckConstraint(
                name: "ck_communities_join_policy",
                table: "communities",
                sql: "join_policy IN ('APPROVAL', 'OPEN')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_users_vehicle_type",
                table: "users");

            migrationBuilder.DropCheckConstraint(
                name: "ck_occupancies_vehicle_type",
                table: "occupancies");

            migrationBuilder.DropCheckConstraint(
                name: "ck_communities_join_policy",
                table: "communities");

            migrationBuilder.DropColumn(
                name: "vehicle_type",
                table: "users");

            migrationBuilder.DropColumn(
                name: "vehicle_type_snapshot",
                table: "occupancies");

            migrationBuilder.DropColumn(
                name: "is_sample",
                table: "communities");

            migrationBuilder.DropColumn(
                name: "join_policy",
                table: "communities");
        }
    }
}
