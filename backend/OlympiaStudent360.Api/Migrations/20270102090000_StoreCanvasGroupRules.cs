using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20270102090000_StoreCanvasGroupRules")]
public sealed class StoreCanvasGroupRules : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<string>("AssignmentGroupRules", "CanvasAssignments", type: "text", nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn("AssignmentGroupRules", "CanvasAssignments");
}
