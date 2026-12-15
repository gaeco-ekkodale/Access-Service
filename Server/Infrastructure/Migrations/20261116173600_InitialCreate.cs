using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace Gaeco.Access.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "access_rule",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    property_identifier = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    right = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_access_rule", x => new { x.use_case_id, x.user_group_id, x.guideline_id, x.classification_identifier, x.property_identifier });
                });

            migrationBuilder.CreateTable(
                name: "accessright",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    guideline_classification_id = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    usergroup_id = table.Column<Guid>(type: "uuid", maxLength: 40, nullable: false),
                    usecase_id = table.Column<Guid>(type: "uuid", maxLength: 40, nullable: false),
                    guidline_classification_property_id = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    right = table.Column<int>(type: "integer", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_accessright", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "classification_rights_publication",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false),
                    hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_classification_rights_publication", x => new { x.use_case_id, x.user_group_id, x.classification_identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_checkpoint",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "text", nullable: true),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    rebuilding = table.Column<bool>(type: "boolean", nullable: false),
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "guideline_classification",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    id = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    code = table.Column<string>(type: "text", nullable: true),
                    parent = table.Column<string>(type: "text", nullable: true),
                    children = table.Column<string>(type: "jsonb", nullable: true),
                    property_count = table.Column<int>(type: "integer", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_classification", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_classification_property",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    classification_identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    position = table.Column<int>(type: "integer", nullable: false),
                    id = table.Column<string>(type: "text", nullable: true),
                    identifier = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    is_required = table.Column<bool>(type: "boolean", nullable: false),
                    is_readonly = table.Column<bool>(type: "boolean", nullable: false),
                    sort_number = table.Column<int>(type: "integer", nullable: false),
                    default_value = table.Column<string>(type: "text", nullable: true),
                    reference = table.Column<string>(type: "text", nullable: true),
                    property_identifier = table.Column<string>(type: "text", nullable: true, collation: "C"),
                    property_set_identifier = table.Column<string>(type: "text", nullable: true, collation: "C"),
                    unkeyed_property = table.Column<string>(type: "jsonb", nullable: true),
                    unkeyed_property_set = table.Column<string>(type: "jsonb", nullable: true),
                    has_assignment = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_id = table.Column<string>(type: "text", nullable: true),
                    assignment_kind = table.Column<string>(type: "text", nullable: true),
                    assignment_min = table.Column<string>(type: "text", nullable: true),
                    assignment_min_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_max = table.Column<string>(type: "text", nullable: true),
                    assignment_max_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_selected_enum_id = table.Column<string>(type: "text", nullable: true),
                    assignment_free_text_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    has_assignment_parent = table.Column<bool>(type: "boolean", nullable: false),
                    assignment_parent_classification_identifier = table.Column<string>(type: "text", nullable: true),
                    assignment_parent_classification_property_id = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_classification_property", x => new { x.guideline_id, x.classification_identifier, x.position });
                });

            migrationBuilder.CreateTable(
                name: "guideline_classification_rebuild",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    content_hash = table.Column<string>(type: "text", nullable: true),
                    property_identifiers = table.Column<string[]>(type: "text[]", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_classification_rebuild", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_guideline",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    schema_version = table.Column<string>(type: "text", nullable: true),
                    guideline_element_id = table.Column<string>(type: "text", nullable: true),
                    guideline_identifier = table.Column<string>(type: "text", nullable: true),
                    guideline_name = table.Column<string>(type: "text", nullable: true),
                    guideline_description = table.Column<string>(type: "text", nullable: true),
                    guideline_definition = table.Column<string>(type: "text", nullable: true),
                    guideline_status = table.Column<string>(type: "text", nullable: true),
                    guideline_version = table.Column<string>(type: "text", nullable: true),
                    domain_id = table.Column<string>(type: "text", nullable: true),
                    domain_identifier = table.Column<string>(type: "text", nullable: true),
                    domain_name = table.Column<string>(type: "text", nullable: true),
                    domain_description = table.Column<string>(type: "text", nullable: true),
                    domain_definition = table.Column<string>(type: "text", nullable: true),
                    domain_status = table.Column<string>(type: "text", nullable: true),
                    domain_version = table.Column<string>(type: "text", nullable: true),
                    complex_data = table.Column<string>(type: "jsonb", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    publication_version = table.Column<long>(type: "bigint", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_guideline", x => x.guideline_id);
                });

            migrationBuilder.CreateTable(
                name: "guideline_guideline_rebuild",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_guideline_rebuild", x => x.guideline_id);
                });

            migrationBuilder.CreateTable(
                name: "guideline_property",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    id = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    kind = table.Column<string>(type: "text", nullable: false),
                    storage_type = table.Column<string>(type: "text", nullable: true),
                    unit_type = table.Column<string>(type: "text", nullable: true),
                    unit_abbreviation = table.Column<string>(type: "text", nullable: true),
                    code = table.Column<string>(type: "text", nullable: true),
                    min = table.Column<string>(type: "text", nullable: true),
                    min_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    max = table.Column<string>(type: "text", nullable: true),
                    max_is_inclusive = table.Column<bool>(type: "boolean", nullable: false),
                    enums = table.Column<string>(type: "jsonb", nullable: true),
                    item = table.Column<string>(type: "jsonb", nullable: true),
                    level = table.Column<int>(type: "integer", nullable: false),
                    referenced_only = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_property", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_property_references",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_property_references", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_property_set",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    id = table.Column<string>(type: "text", nullable: true),
                    name = table.Column<string>(type: "text", nullable: true),
                    description = table.Column<string>(type: "text", nullable: true),
                    definition = table.Column<string>(type: "text", nullable: true),
                    status = table.Column<string>(type: "text", nullable: true),
                    version = table.Column<string>(type: "text", nullable: true),
                    referenced_only = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_property_set", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "guideline_property_set_references",
                columns: table => new
                {
                    guideline_id = table.Column<Guid>(type: "uuid", nullable: false),
                    identifier = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_guideline_property_set_references", x => new { x.guideline_id, x.identifier });
                });

            migrationBuilder.CreateTable(
                name: "kafka_dead_letter",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    topic = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    offset = table.Column<long>(type: "bigint", nullable: false),
                    key = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    value = table.Column<string>(type: "text", nullable: false),
                    consumer_name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    error_message = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    failed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    retry_count = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_kafka_dead_letter", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "rights_publication_request",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_rights_publication_request", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "topic_position",
                columns: table => new
                {
                    topic = table.Column<string>(type: "character varying(249)", maxLength: 249, nullable: false),
                    topic_id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    next_offset = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_topic_position", x => x.topic);
                });

            migrationBuilder.CreateTable(
                name: "use_case_cleanup",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    deleted = table.Column<bool>(type: "boolean", nullable: false),
                    since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_use_case_cleanup", x => x.use_case_id);
                });

            migrationBuilder.CreateTable(
                name: "usecase_checkpoint",
                columns: table => new
                {
                    topic = table.Column<string>(type: "text", nullable: false, collation: "C"),
                    partition = table.Column<int>(type: "integer", nullable: false),
                    next_offset = table.Column<long>(type: "bigint", nullable: false),
                    topic_id = table.Column<string>(type: "text", nullable: true),
                    generation = table.Column<long>(type: "bigint", nullable: false),
                    rebuilding = table.Column<bool>(type: "boolean", nullable: false),
                    consumer_group = table.Column<string>(type: "text", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usecase_checkpoint", x => new { x.topic, x.partition });
                });

            migrationBuilder.CreateTable(
                name: "usecase_use_case",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: false),
                    generation = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usecase_use_case", x => x.use_case_id);
                });

            migrationBuilder.CreateTable(
                name: "usecase_use_case_rebuild",
                columns: table => new
                {
                    use_case_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usecase_use_case_rebuild", x => x.use_case_id);
                });

            migrationBuilder.CreateTable(
                name: "user_group_publication",
                columns: table => new
                {
                    user_group_id = table.Column<Guid>(type: "uuid", nullable: false),
                    hash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_group_publication", x => x.user_group_id);
                });

            migrationBuilder.CreateTable(
                name: "usergroup",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    path = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    missing_since = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_usergroup", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_access_rule_guideline_id",
                table: "access_rule",
                column: "guideline_id");

            migrationBuilder.CreateIndex(
                name: "IX_accessright_guideline_classification_id",
                table: "accessright",
                column: "guideline_classification_id");

            migrationBuilder.CreateIndex(
                name: "IX_accessright_usecase_usergroup_classification",
                table: "accessright",
                columns: new[] { "usecase_id", "usergroup_id", "guideline_classification_id" });

            migrationBuilder.CreateIndex(
                name: "IX_guideline_classification_identifier",
                table: "guideline_classification",
                column: "identifier");

            migrationBuilder.CreateIndex(
                name: "IX_guideline_cp_classification_property",
                table: "guideline_classification_property",
                columns: new[] { "classification_identifier", "property_identifier" });

            migrationBuilder.CreateIndex(
                name: "IX_guideline_cp_guideline_property",
                table: "guideline_classification_property",
                columns: new[] { "guideline_id", "property_identifier" });

            migrationBuilder.CreateIndex(
                name: "IX_kafka_dead_letter_failed_at",
                table: "kafka_dead_letter",
                column: "failed_at");

            migrationBuilder.CreateIndex(
                name: "IX_rights_publication_request_use_case_id_user_group_id",
                table: "rights_publication_request",
                columns: new[] { "use_case_id", "user_group_id" });

            migrationBuilder.Sql("ANALYZE;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "access_rule");

            migrationBuilder.DropTable(
                name: "accessright");

            migrationBuilder.DropTable(
                name: "classification_rights_publication");

            migrationBuilder.DropTable(
                name: "guideline_checkpoint");

            migrationBuilder.DropTable(
                name: "guideline_classification");

            migrationBuilder.DropTable(
                name: "guideline_classification_property");

            migrationBuilder.DropTable(
                name: "guideline_classification_rebuild");

            migrationBuilder.DropTable(
                name: "guideline_guideline");

            migrationBuilder.DropTable(
                name: "guideline_guideline_rebuild");

            migrationBuilder.DropTable(
                name: "guideline_property");

            migrationBuilder.DropTable(
                name: "guideline_property_references");

            migrationBuilder.DropTable(
                name: "guideline_property_set");

            migrationBuilder.DropTable(
                name: "guideline_property_set_references");

            migrationBuilder.DropTable(
                name: "kafka_dead_letter");

            migrationBuilder.DropTable(
                name: "rights_publication_request");

            migrationBuilder.DropTable(
                name: "topic_position");

            migrationBuilder.DropTable(
                name: "use_case_cleanup");

            migrationBuilder.DropTable(
                name: "usecase_checkpoint");

            migrationBuilder.DropTable(
                name: "usecase_use_case");

            migrationBuilder.DropTable(
                name: "usecase_use_case_rebuild");

            migrationBuilder.DropTable(
                name: "user_group_publication");

            migrationBuilder.DropTable(
                name: "usergroup");
        }
    }
}
