const assert = require('node:assert/strict');
const { test } = require('node:test');
const { readFileSync } = require('node:fs');
const ts = require('typescript');
const { Workbook } = require('exceljs');
require('@angular/compiler');
require.extensions['.ts'] = (loaded, filename) => loaded._compile(ts.transpileModule(readFileSync(filename, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true },
}).outputText, filename);
const { createIbTemplate, validateIbWorkbook, readSchoolIbWorkbook, readIbExcel } = require('../src/app/transcripts/ib-transcript-excel.ts');
const { historicalScore, historicalRowError, withHistoricalResults } = require('../src/app/transcripts/transcript-historical.ts');
const { ibPredictedTotal, ibPredictedTotalLabel } = require('../src/app/transcripts/transcript-display.ts');
const { transcriptRecordError, hasTranscriptCustomizations } = require('../src/app/transcripts/transcript-edit.ts');
const { StudentTranscriptComponent } = require('../src/app/transcripts/student-transcript.component.ts');

const source = () => ({ studentProfileId: 10, sisUserId: 'new-student', studentName: 'Test Student',
  record: { revision: 0, years: [] }, years: [], subjectOptions: [], totalSubjects: 0, totalStudents: 1, totalAcademicYears: 0 });
const template = record => createIbTemplate(record, key => key);
const addRow = (book, sheet, values, row = 2) => { book.getWorksheet(sheet).getRow(row).values = values; };
const issue = (result, key) => assert.ok(result.issues.some(issue => issue.key === key), JSON.stringify(result.issues));
const row = (overrides = {}) => ({ subjectCode: 'transfer-math', subjectName: 'Mathematics', scale: 'ten-point', semester1: '8', semester2: '9', credit: 1, ...overrides });
const grade = () => ({ gradeLevel: '9', subjects: [], classOptions: [], subjectPage: 1, subjectPageSize: 0, totalSubjects: 0, totalSubjectPages: 0 });

test('template supports previous-school scores, narrative history and senior IB results in one atomic preview', async () => {
  const record = source(), before = structuredClone(record), book = template(record);
  addRow(book, 'Previous Results', ['2023-2024', 9, 'transfer-math', 'Mathematics', 'ten-point', 8, 9, null, 1, 'Previous School']);
  addRow(book, 'Previous Results', ['2023-2024', 9, 'transfer-history', 'History', 'letter', 'A', 'A+', 'A+', 0.5, 'Previous School'], 3);
  addRow(book, 'Study History', ['2022-2023', 8, 'International school', 'narrative', 'Different grading system. See original transcript.', 'https://school.example.org/report.pdf']);
  addRow(book, 'Study History', ['2026-2027', 12, null, 'grades', null, null, 2, '40-'], 3);
  addRow(book, 'IB Subjects', ['2026-2027', 12, 'math', 'Mathematics', 'HL', '7-', 6.5, 7, null, null]);
  const buffer = await book.xlsx.writeBuffer();
  const preview = await readIbExcel(buffer.buffer.slice(buffer.byteOffset, buffer.byteOffset + buffer.byteLength), record);
  assert.deepEqual(preview.issues, []);
  assert.equal(preview.historicalRows.length, 2); assert.equal(preview.studyRows.length, 2); assert.equal(preview.rows.length, 1);
  assert.equal(preview.record.years.length, 3);
  assert.equal(preview.record.years.find(year => year.gradeLevel === '9').historicalSubjects[0].semester1, '8');
  assert.equal(preview.record.years.find(year => year.gradeLevel === '12').ibCorePoints, 2);
  assert.equal(preview.record.years.find(year => year.gradeLevel === '8').displayMode, 'narrative');
  assert.deepEqual(record, before);
});

test('invalid historical grades block the entire workbook, including otherwise valid IB rows', () => {
  const book = template(source());
  addRow(book, 'IB Subjects', ['2026-2027', 12, 'math', 'Math', 'HL', 7]);
  addRow(book, 'Previous Results', ['2023-2024', 9, 'transfer-math', 'Mathematics', 'ten-point', 100]);
  const preview = validateIbWorkbook(book, source());
  assert.equal(preview.record, null); issue(preview, 'transcript.history.invalidMark');
  assert.equal(preview.rows.length, 1);
});

test('formula cells, duplicate historical codes and invalid scales cannot be imported', () => {
  for (const invalid of [
    ['2023-2024', 9, 'transfer-math', 'Math', 'ten-point', { formula: '4+4', result: 8 }],
    ['2023-2024', 9, 'transfer-math', 'Math', 'unknown', 8],
    ['2023-2024', 9, 'transfer-math', 'Math', 'letter', 'A++'],
    ['2023-2024', 9, 'transfer-math', 'Math', 'gpa', 3.8],
  ]) {
    const book = template(source()); addRow(book, 'Previous Results', invalid);
    assert.equal(validateIbWorkbook(book, source()).record, null);
  }
  const book = template(source());
  addRow(book, 'Previous Results', ['2023-2024', 9, 'transfer-math', 'Math', 'ten-point', 8]);
  addRow(book, 'Previous Results', ['2023-2024', 9, 'TRANSFER-MATH', 'Math again', 'ten-point', 9], 3);
  const preview = validateIbWorkbook(book, source()); assert.equal(preview.record, null); issue(preview, 'transcript.import.duplicate');
});

test('a transfer result cannot overwrite Canvas scores and unsafe source links are rejected', () => {
  const record = source(); record.years = [{ academicYear: '2023-2024', grades: [{ ...grade(), subjects: [{ subjectCode: 'math', subject: 'Canvas Math' }] }] }];
  const book = template(record); addRow(book, 'Previous Results', ['2023-2024', 9, 'MATH', 'Math', 'ten-point', 8]);
  const preview = validateIbWorkbook(book, record);
  assert.equal(preview.record, null); issue(preview, 'transcript.history.canvasConflict');
  for (const url of ['javascript:alert(1)', 'http://school.example.org/report.pdf', 'https://user:password@school.example.org/report.pdf']) {
    const book = template(source()); addRow(book, 'Study History', ['2023-2024', 9, 'Old school', 'narrative', 'Study history', url]);
    const result = validateIbWorkbook(book, source()); assert.equal(result.record, null); issue(result, 'transcript.history.invalidUrl');
  }
});

test('reimport preserves omitted years and subjects while blank cells in imported rows clear old marks', () => {
  const record = source(); record.record.years = [{ academicYear: '2023-2024', gradeLevel: '9', credits: [], ibSubjects: [], historicalSubjects: [row({ fullYear: '9' }), row({ subjectCode: 'transfer-history', subjectName: 'History' })] }];
  const book = template(record);
  book.getWorksheet('Previous Results').getRow(3).values = [];
  addRow(book, 'Previous Results', ['2023-2024', 9, 'transfer-math', 'Mathematics', 'ten-point', 8, null, 9, 0]);
  const preview = validateIbWorkbook(book, record);
  assert.deepEqual(preview.issues, []);
  assert.equal(preview.record.years[0].historicalSubjects.length, 2);
  assert.equal(preview.record.years[0].historicalSubjects[0].semester2, null);
  assert.equal(preview.record.years[0].historicalSubjects[0].credit, 0);
});

test('original scales and zero marks are preserved and numeric annual results use the school weighting', () => {
  for (const [mark, scale, expected] of [['0', 'ten-point', 0], ['10', 'ten-point', 100], ['A+', 'letter', 95], ['0.7', 'gpa', 0], ['4.2', 'gpa', 95]])
    assert.equal(historicalScore(mark, scale), expected);
  assert.equal(historicalScore('3.8', 'gpa'), null);
  const year = { academicYear: '2023-2024', gradeLevel: '9', historicalSubjects: [row(), row({ subjectCode: 'history', scale: 'letter', fullYear: 'A+', semester1: null, semester2: null, credit: 0.5 }), row({ subjectCode: 'service', fullYear: 'Pass', semester1: null, semester2: null })] };
  const projected = withHistoricalResults(grade(), year);
  assert.equal(projected.subjects[0].yearAverage, 86.7); assert.equal(projected.gpa, 3.87);
  assert.equal(projected.subjects[1].historicalFullYear, 'A+'); assert.equal(projected.subjects[2].isPassFail, true);
  assert.equal(projected.averageScore, null);
  const incomplete = withHistoricalResults(grade(), { ...year, historicalSubjects: [row({ scale: 'letter', semester1: 'A+', semester2: 'B' })] });
  assert.equal(incomplete.subjects[0].yearAverage, null); assert.equal(incomplete.gpa, null); assert.equal(incomplete.semester1Gpa, 4.2);
});

test('narrative mode hides the score table without deleting the saved marks and reset detects historical customizations', () => {
  const year = { academicYear: '2023-2024', gradeLevel: '9', credits: [], ibSubjects: [], historicalSubjects: [row()], displayMode: 'narrative', studyNotes: 'Different scale', sourceTranscriptUrl: 'https://school.example.org/report.pdf' };
  const projected = withHistoricalResults(grade(), year);
  assert.deepEqual(projected.subjects, []); assert.equal(projected.gpa, null); assert.equal(year.historicalSubjects.length, 1);
  assert.equal(hasTranscriptCustomizations({ revision: 1, years: [year] }), true);
  assert.equal(transcriptRecordError({ revision: 1, years: [year] }), null);
});

function schoolBook({ duplicate = false, formula = false, invalidLevel = false } = {}) {
  const book = new Workbook(), sheet = book.addWorksheet('Bảng điểm IB');
  sheet.mergeCells('A1:C1'); // Google Sheets exports include merged regions with empty masters.
  sheet.mergeCells('F2:O2'); sheet.getCell('F2').value = 'DP2027 PREDICTED GRADE (ĐIỂM DỰ ĐOÁN)';
  sheet.mergeCells('P2:Q2'); sheet.getCell('P2').value = 'TERM 1 - Year 1 (G11)';
  sheet.mergeCells('R2:S2'); sheet.getCell('R2').value = 'TERM 2 - YEAR 2 (G12)';
  ['CAS', 'TOK', 'EE', 'CORE SCORE', 'Mathematics', 'Literature', 'English', 'History', 'Physics', 'Chemistry', 'Total (/45)', 'Mathematics', 'Literature', 'Mathematics', 'Literature']
    .forEach((name, index) => sheet.getCell(3, index + 6).value = name);
  sheet.getCell('D4').value = 'Test Student'; sheet.mergeCells('D4:D5');
  ['CORE', 'CORE', 'CORE', null, 'HL', 'SL', 'HL', 'SL', 'HL', 'SL', null, 'HL', 'SL', invalidLevel ? 'SL' : 'HL', 'SL']
    .forEach((value, index) => sheet.getCell(4, index + 6).value = value);
  ['Pass', 'B', 'B', '2.00', '7-', '6.00', '6.00', '7-', '6.00', '6.00', '40.00-', formula ? { formula: '3+3.5', result: 6.5 } : '6.50', '5.00', '7.00', '6.00']
    .forEach((value, index) => sheet.getCell(5, index + 6).value = value);
  sheet.getCell('D6').value = duplicate ? 'Test Student' : 'Another Student'; sheet.mergeCells('D6:D7'); sheet.getCell('J6').value = 'HL'; sheet.getCell('J7').value = 1;
  return book;
}

test('the school’s wide paired-row format imports only the selected student with explicit year mapping', () => {
  const preview = readSchoolIbWorkbook(schoolBook(), source(), '2025-2026');
  assert.deepEqual(preview.issues, []);
  const senior = preview.record.years.find(year => year.gradeLevel === '12'), junior = preview.record.years.find(year => year.gradeLevel === '11');
  assert.equal(senior.ibCorePoints, 2); assert.equal(senior.ibPredictedTotal, '40-');
  assert.equal(senior.ibSubjects.find(row => row.subjectName === 'Mathematics').predictedGrade, '7-');
  assert.equal(senior.ibSubjects.find(row => row.subjectName === 'Mathematics').term2, '7');
  assert.equal(junior.ibSubjects.find(row => row.subjectName === 'Mathematics').term1, '6.5');
  assert.equal(senior.ibSubjects.find(row => row.subjectName === 'TOK').level, 'CORE');
  assert.equal(senior.ibSubjects.find(row => row.subjectName === 'TOK').predictedGrade, 'B');
  assert.equal(ibPredictedTotal(sourceWith(preview.record), ['2026-2027']), 40);
  assert.equal(ibPredictedTotalLabel(sourceWith(preview.record), ['2026-2027']), '40-');
});
function sourceWith(record) { return { ...source(), record }; }

test('wide imports reject missing years, missing or ambiguous students, level conflicts and formula marks', () => {
  issue(readSchoolIbWorkbook(schoolBook(), source(), ''), 'transcript.import.schoolYearRequired');
  issue(readSchoolIbWorkbook(schoolBook(), { ...source(), studentName: 'Missing Student' }, '2025-2026'), 'transcript.import.schoolStudentMissing');
  issue(readSchoolIbWorkbook(schoolBook({ duplicate: true }), source(), '2025-2026'), 'transcript.import.schoolAmbiguous');
  issue(readSchoolIbWorkbook(schoolBook({ invalidLevel: true }), source(), '2025-2026'), 'transcript.import.schoolLevelConflict');
  const result = readSchoolIbWorkbook(schoolBook({ formula: true }), source(), '2025-2026');
  assert.equal(result.record, null); issue(result, 'transcript.import.literal');
});

test('qualified totals preserve teacher input and half-point marks are accepted only for terms', () => {
  const book = template(source()); addRow(book, 'IB Subjects', ['2026-2027', 12, 'math', 'Math', 'HL', '6+', 6.5, 1.5, 7, null]);
  assert.deepEqual(validateIbWorkbook(book, source()).issues, []);
  book.getWorksheet('IB Subjects').getCell('F2').value = 6.5;
  issue(validateIbWorkbook(book, source()), 'transcript.import.mark');
  book.getWorksheet('IB Subjects').getCell('F2').value = '6+'; book.getWorksheet('IB Subjects').getCell('G2').value = 7.5;
  issue(validateIbWorkbook(book, source()), 'transcript.import.mark');
});

test('inconsistent school names within a year are rejected rather than silently replacing provenance', () => {
  const record = source(), book = template(record);
  addRow(book, 'Previous Results', ['2023-2024', 9, 'transfer-math', 'Math', 'ten-point', 8, 9, null, 1, 'School A']);
  addRow(book, 'Previous Results', ['2023-2024', 9, 'transfer-history', 'History', 'ten-point', 8, 9, null, 1, 'School B'], 3);
  const result = validateIbWorkbook(book, record);
  assert.equal(result.record, null); issue(result, 'transcript.history.schoolConflict');
});

test('percentage views retain original letter and GPA results instead of presenting invented percentages', () => {
  const component = Object.assign(Object.create(StudentTranscriptComponent.prototype), {
    activeTranscriptType: () => 'international', scoreScale: () => 'percentage',
  });
  const projected = withHistoricalResults(grade(), { academicYear: '2023-2024', gradeLevel: '9', historicalSubjects: [row({ scale: 'letter', semester1: 'A+', semester2: 'A', fullYear: 'A' })] });
  assert.equal(component.subjectScore(projected.subjects[0], 'semester1', '9'), 'A+');
  assert.equal(component.subjectScore(projected.subjects[0], 'fullYear', '9'), 'A');
});
