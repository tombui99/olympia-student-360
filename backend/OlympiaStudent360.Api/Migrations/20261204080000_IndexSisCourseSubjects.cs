using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OlympiaStudent360.Api.Data;

namespace OlympiaStudent360.Api.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261204080000_IndexSisCourseSubjects")]
public sealed class IndexSisCourseSubjects : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql("""
        UPDATE `SisWarehouseRecords`
        SET `SubjectId` = JSON_UNQUOTE(JSON_EXTRACT(`PayloadJson`, '$.subject.id'))
        WHERE `Endpoint` = 'courses' AND `SubjectId` IS NULL
          AND JSON_VALID(`PayloadJson`)
          AND CHAR_LENGTH(JSON_UNQUOTE(JSON_EXTRACT(`PayloadJson`, '$.subject.id'))) BETWEEN 1 AND 100
          AND JSON_UNQUOTE(JSON_EXTRACT(`PayloadJson`, '$.subject.id')) REGEXP '^[0-9]+$';
        """);

    protected override void Down(MigrationBuilder migrationBuilder) { }
}
