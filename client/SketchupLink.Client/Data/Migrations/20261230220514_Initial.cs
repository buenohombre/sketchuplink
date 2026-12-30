using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SketchupLink.Client.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "projects",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_projects", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "layout_drawings",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    project_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    file_name = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    page_format = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    page_count = table.Column<int>(type: "integer", nullable: false),
                    unique_panel_count = table.Column<int>(type: "integer", nullable: false),
                    total_panel_count = table.Column<int>(type: "integer", nullable: false),
                    total_hole_count = table.Column<int>(type: "integer", nullable: false),
                    size_bytes = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_layout_drawings", x => x.id);
                    table.ForeignKey(
                        name: "fk_layout_drawings_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "panel_containers",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    project_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    parent_container_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    position = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    color = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: true),
                    transformation = table.Column<double[]>(type: "double precision[]", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_panel_containers", x => x.id);
                    table.ForeignKey(
                        name: "fk_panel_containers_panel_containers_parent_container_id",
                        column: x => x.parent_container_id,
                        principalTable: "panel_containers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_panel_containers_projects_project_id",
                        column: x => x.project_id,
                        principalTable: "projects",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "layout_drawing_contents",
                columns: table => new
                {
                    layout_drawing_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    content = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_layout_drawing_contents", x => x.layout_drawing_id);
                    table.ForeignKey(
                        name: "fk_layout_drawing_contents_layout_drawings_layout_drawing_id",
                        column: x => x.layout_drawing_id,
                        principalTable: "layout_drawings",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "panels",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    container_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    width_mm = table.Column<double>(type: "double precision", nullable: false),
                    height_mm = table.Column<double>(type: "double precision", nullable: false),
                    thickness_mm = table.Column<double>(type: "double precision", nullable: false),
                    faces_json = table.Column<string>(type: "jsonb", nullable: false),
                    x_mm = table.Column<double>(type: "double precision", nullable: false),
                    y_mm = table.Column<double>(type: "double precision", nullable: false),
                    z_mm = table.Column<double>(type: "double precision", nullable: false),
                    transformation = table.Column<double[]>(type: "double precision[]", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_panels", x => x.id);
                    table.ForeignKey(
                        name: "fk_panels_panel_containers_container_id",
                        column: x => x.container_id,
                        principalTable: "panel_containers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "cutouts",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    panel_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    face_number = table.Column<int>(type: "integer", nullable: false),
                    reference_edge = table.Column<int>(type: "integer", nullable: false),
                    preset = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    applied = table.Column<bool>(type: "boolean", nullable: false),
                    shapes_json = table.Column<string>(type: "jsonb", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_cutouts", x => x.id);
                    table.ForeignKey(
                        name: "fk_cutouts_panels_panel_id",
                        column: x => x.panel_id,
                        principalTable: "panels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "drillings",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    panel_id = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    face_number = table.Column<int>(type: "integer", nullable: false),
                    reference_edge = table.Column<int>(type: "integer", nullable: true),
                    edge_offset_mm = table.Column<double>(type: "double precision", nullable: true),
                    preset = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    applied = table.Column<bool>(type: "boolean", nullable: false),
                    line_start_u_mm = table.Column<double>(type: "double precision", nullable: false),
                    line_start_v_mm = table.Column<double>(type: "double precision", nullable: false),
                    line_end_u_mm = table.Column<double>(type: "double precision", nullable: false),
                    line_end_v_mm = table.Column<double>(type: "double precision", nullable: false),
                    holes_json = table.Column<string>(type: "jsonb", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_drillings", x => x.id);
                    table.ForeignKey(
                        name: "fk_drillings_panels_panel_id",
                        column: x => x.panel_id,
                        principalTable: "panels",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_cutouts_panel_id_position",
                table: "cutouts",
                columns: new[] { "panel_id", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_drillings_panel_id_position",
                table: "drillings",
                columns: new[] { "panel_id", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_layout_drawings_project_id_created_at",
                table: "layout_drawings",
                columns: new[] { "project_id", "created_at" });

            migrationBuilder.CreateIndex(
                name: "ix_panel_containers_parent_container_id",
                table: "panel_containers",
                column: "parent_container_id");

            migrationBuilder.CreateIndex(
                name: "ix_panel_containers_project_id_parent_container_id_position",
                table: "panel_containers",
                columns: new[] { "project_id", "parent_container_id", "position" });

            migrationBuilder.CreateIndex(
                name: "ix_panels_container_id_position",
                table: "panels",
                columns: new[] { "container_id", "position" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "cutouts");

            migrationBuilder.DropTable(
                name: "drillings");

            migrationBuilder.DropTable(
                name: "layout_drawing_contents");

            migrationBuilder.DropTable(
                name: "panels");

            migrationBuilder.DropTable(
                name: "layout_drawings");

            migrationBuilder.DropTable(
                name: "panel_containers");

            migrationBuilder.DropTable(
                name: "projects");
        }
    }
}
