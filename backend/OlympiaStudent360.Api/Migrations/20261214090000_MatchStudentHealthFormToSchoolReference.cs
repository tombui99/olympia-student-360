using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using OlympiaStudent360.Api.Data;

#nullable disable

namespace OlympiaStudent360.Api.Migrations;

[DbContext(typeof(AppDbContext))]
[Migration("20261214090000_MatchStudentHealthFormToSchoolReference")]
public sealed class MatchStudentHealthFormToSchoolReference : Migration
{
    // School reference inspected on 14 December 2026:
    // https://forms.cloud.microsoft/Pages/ResponsePage.aspx?id=xmBop-2RaUq1HzY0Plo2d9lOya3lo3JEujBs7fdYEABURUxISjhTRE41M0tDTTBCVkRNMktCNUJJVy4u
    // Student name and class are supplied by Student 360 verification.
    internal const string DefinitionJson = """
    {
      "sections": [
        {
          "id": "health_student_information",
          "title": "THÔNG TIN HỌC SINH VÀ LIÊN HỆ KHẨN CẤP / STUDENT INFORMATION AND EMERGENCY CONTACT",
          "questions": [
            {
              "id": "health_school_level",
              "label": "Cấp học / School level.",
              "type": "multipleChoice",
              "required": true,
              "options": [
                "Mầm non /Kindergarten",
                "Tiểu học / Primary school",
                "Trung học cơ sở / Middle school",
                "Trung học phổ thông / High school"
              ],
              "rows": [],
              "columns": [],
              "branches": []
            },
            {
              "id": "health_date_of_birth",
              "label": "Ngày sinh / Date of birth.",
              "type": "date",
              "required": true,
              "options": [],
              "rows": [],
              "columns": [],
              "branches": []
            },
            {
              "id": "health_gender",
              "label": "Giới tính / Gender.",
              "type": "multipleChoice",
              "required": true,
              "options": [
                "Nam / Male",
                "Nữ/ Female"
              ],
              "rows": [],
              "columns": [],
              "branches": []
            }
          ]
        },
        {
          "id": "health_information",
          "title": "THÔNG TIN SỨC KHỎE HỌC SINH / STUDENT HEALTH INFORMATION",
          "questions": [
            {
              "id": "health_changed",
              "label": "Con có thay đổi thông tin sức khỏe so với lần khai báo trước không? Have your health details changed since your last declaration?",
              "type": "multipleChoice",
              "required": true,
              "options": [
                "Không có thay đổi, tôi không cần cập nhật thêm thông tin/ There are no changes; I do not need to provide any further information.",
                "Có thay đổi, tôi muốn cập nhật/bổ sung thông tin sức khỏe của con/ There have been changes, and I would like to update or add to my child's health information."
              ],
              "rows": [],
              "columns": [],
              "branches": [
                {
                  "value": "Không có thay đổi, tôi không cần cập nhật thêm thông tin/ There are no changes; I do not need to provide any further information.",
                  "targetSectionId": "__submit"
                },
                {
                  "value": "Có thay đổi, tôi muốn cập nhật/bổ sung thông tin sức khỏe của con/ There have been changes, and I would like to update or add to my child's health information.",
                  "targetQuestionId": "health_allergies"
                }
              ],
              "branchingMode": "immediate"
            },
            {
              "id": "health_allergies",
              "label": "Các lưu ý liên quan đến dị ứng/ Notes regarding allergies",
              "type": "multipleChoice",
              "required": true,
              "options": [
                "Không/ No",
                "Có/ Yes"
              ],
              "rows": [],
              "columns": [],
              "branches": [
                {
                  "value": "Không/ No",
                  "targetQuestionId": "health_activity"
                },
                {
                  "value": "Có/ Yes",
                  "targetQuestionId": "health_allergies_detail"
                }
              ],
              "branchingMode": "immediate"
            },
            {
              "id": "health_allergies_detail",
              "label": "Chi tiết lưu ý về dị ứng/ Details regarding allergies",
              "type": "shortText",
              "required": false,
              "options": [],
              "rows": [],
              "columns": [],
              "branches": []
            },
            {
              "id": "health_activity",
              "label": "Các lưu ý liên quan đến vận động/ Points to consider regarding physical activity",
              "type": "multipleChoice",
              "required": true,
              "options": [
                "Không/ No",
                "Có/ Yes"
              ],
              "rows": [],
              "columns": [],
              "branches": [
                {
                  "value": "Không/ No",
                  "targetQuestionId": "health_meals"
                },
                {
                  "value": "Có/ Yes",
                  "targetQuestionId": "health_activity_detail"
                }
              ],
              "branchingMode": "immediate"
            },
            {
              "id": "health_activity_detail",
              "label": "Chi tiết lưu ý về vận động/ Details regarding physical activity",
              "type": "shortText",
              "required": false,
              "options": [],
              "rows": [],
              "columns": [],
              "branches": []
            },
            {
              "id": "health_meals",
              "label": "Các lưu ý liên quan đến các bữa ăn/ Notes regarding meals",
              "type": "multipleChoice",
              "required": true,
              "options": [
                "Không/ No",
                "Có/ Yes"
              ],
              "rows": [],
              "columns": [],
              "branches": [
                {
                  "value": "Không/ No",
                  "targetQuestionId": "health_other"
                },
                {
                  "value": "Có/ Yes",
                  "targetQuestionId": "health_meals_detail"
                }
              ],
              "branchingMode": "immediate"
            },
            {
              "id": "health_meals_detail",
              "label": "Chi tiết lưu ý về bữa ăn/ Meal details and notes",
              "type": "shortText",
              "required": false,
              "options": [],
              "rows": [],
              "columns": [],
              "branches": []
            },
            {
              "id": "health_other",
              "label": "Các lưu ý khác (nếu có)/ Other notes (if any)",
              "type": "shortText",
              "required": false,
              "options": [],
              "rows": [],
              "columns": [],
              "branches": []
            }
          ]
        }
      ]
    }
    """;

    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(UpgradeSql());

    internal static string UpgradeSql()
    {
        var definition = JsonNode.Parse(DefinitionJson)!;
        var healthQuestions = definition["sections"]![1]!["questions"]!.AsArray();
        var ids = healthQuestions.ToDictionary(q => q!["id"]!.GetValue<string>(), q => ExistingId(q!["label"]!.GetValue<string>(), q["id"]!.GetValue<string>()));
        var replacements = new List<string>();
        for (var index = 0; index < healthQuestions.Count; index++)
        {
            var question = healthQuestions[index]!;
            replacements.Add($"'$.sections[1].questions[{index}].id', {ids[question["id"]!.GetValue<string>()]}");
            var branches = question["branches"]!.AsArray();
            for (var branchIndex = 0; branchIndex < branches.Count; branchIndex++)
                if (branches[branchIndex]!["targetQuestionId"] is { } target)
                    replacements.Add($"'$.sections[1].questions[{index}].branches[{branchIndex}].targetQuestionId', {ids[target.GetValue<string>()]}");
        }
        return $"""
            UPDATE `CustomForms`
            SET `DefinitionJson` = JSON_SET({SqlString(DefinitionJson)}, {string.Join(", ", replacements)}),
                `UpdatedAt` = UTC_TIMESTAMP(6)
            WHERE `PublicId` = 'dac338a8baf33c1f971c1326'
              AND `Title` = 'PHIẾU CẬP NHẬT THÔNG TIN SỨC KHỎE HỌC SINH/ STUDENT HEALTH INFORMATION UPDATE FORM';
            """;
    }

    private static string ExistingId(string label, string fallback) =>
        // Locate by label, including both API JSON casings, to retain historical
        // response column IDs even if the school reordered its existing questions.
        $"COALESCE(JSON_UNQUOTE(JSON_EXTRACT(`DefinitionJson`, REPLACE(REPLACE(JSON_UNQUOTE(JSON_SEARCH(`DefinitionJson`, 'one', {SqlString(label)}, NULL, '$.Sections[*].Questions[*].Label', '$.sections[*].questions[*].label')), '.Label', '.Id'), '.label', '.id'))), {SqlString(fallback)})";

    private static string SqlString(string value) => "'" + value.Replace("'", "''") + "'";

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        // Retain the repaired form and subsequent school edits on application rollback.
        // Existing responses and their question snapshots are never modified.
    }
}
