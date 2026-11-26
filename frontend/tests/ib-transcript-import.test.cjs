const assert = require('node:assert/strict');
const { test } = require('node:test');
const { readFileSync } = require('node:fs');
const ts = require('typescript');
require('@angular/compiler');
const { signal } = require('@angular/core');
const { Subject, of, throwError } = require('rxjs');
const { Workbook } = require('exceljs');

require.extensions['.ts'] = (loaded, filename) => loaded._compile(ts.transpileModule(readFileSync(filename, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true },
}).outputText, filename);
const { createIbTemplate, validateIbWorkbook, readIbExcel, isBoundedXlsx } = require('../src/app/transcripts/ib-transcript-excel.ts');
const { IbTranscriptImportComponent } = require('../src/app/transcripts/ib-transcript-import.component.ts');
const { StudentTranscriptComponent } = require('../src/app/transcripts/student-transcript.component.ts');

function source() {
  return { studentProfileId: 4253, studentName: 'Học sinh thử nghiệm', sisUserId: 'student.01', canEditRecord: true,
    totalAcademicYears: 1, totalStudents: 1, totalSubjects: 2, subjectOptions: [],
    record: { revision: 3, transcriptName: 'Official Name', notes: 'Keep notes', ibCorePoints: 0,
      graduationDate: '2027-06-01', years: [{ academicYear: '2026-2027', gradeLevel: '12', showAverage: false,
        bilingual: { academic: { fullYear: 'Good' } }, credits: [{ subjectCode: 'math', credit: 0.5 }],
        ibSubjects: [{ subjectCode: 'math', subjectName: 'Mathematics', level: 'HL', predictedGrade: '5', term1: '4' },
          { subjectCode: 'history', subjectName: 'History', level: 'SL', term1: '6' }] }] },
    years: [{ academicYear: '2026-2027', grades: [{ gradeLevel: '12', subjects: [
      { subjectCode: 'math', subject: 'Math', englishName: 'Mathematics', credit: 1 },
      { subjectCode: 'english', subject: 'English', englishName: 'English', credit: 1 },
    ] }] }] };
}
function template(record = source()) { return createIbTemplate(record, key => key); }
function dataWorkbook(record = source(), rows = [['2026-2027', 12, 'math', 'Mathematics', 'HL', 7, 6, 7, null, null]]) {
  const workbook = template(record), sheet = workbook.getWorksheet('IB Subjects');
  for (let index = 2; index <= 601; index++) for (let col = 1; col <= 10; col++) sheet.getCell(index, col).value = null;
  rows.forEach((row, index) => row.forEach((value, col) => sheet.getCell(index + 2, col + 1).value = value));
  return workbook;
}
const bufferOf = async workbook => {
  const buffer = await workbook.xlsx.writeBuffer();
  return buffer.buffer.slice(buffer.byteOffset, buffer.byteOffset + buffer.byteLength);
};
const issue = (preview, key, cell) => assert.ok(preview.issues.some(row => row.key === `transcript.import.${key}` && (!cell || row.cell === cell)), JSON.stringify(preview.issues));

test('downloaded XLSX round-trips with typed grades, student context, dropdowns and no invented results', async () => {
  const record = source(), workbook = template(record), buffer = await bufferOf(workbook);
  assert.equal(isBoundedXlsx(buffer), true);
  const loaded = new Workbook(); await loaded.xlsx.load(buffer);
  assert.equal(loaded.getWorksheet('Instructions').getCell('B2').value, 4253);
  assert.equal(loaded.getWorksheet('IB Subjects').getCell('F2').value, 5);
  assert.equal(loaded.getWorksheet('IB Subjects').getCell('B601').dataValidation.type, 'list');
  const preview = await readIbExcel(buffer, record);
  assert.deepEqual(preview.issues, []);
  assert.equal(preview.rows.length, 2, 'unfilled English placeholder is skipped');
  assert.equal(preview.record.years[0].ibSubjects[0].predictedGrade, '5');
  assert.equal(preview.record.ibCorePoints, 0);
});

test('imports update matching subjects, add another year and preserve omitted subjects and other formats', () => {
  const record = source(), original = structuredClone(record);
  const workbook = dataWorkbook(record, [
    ['2026-2027', 12, 'MATH', 'Mathematics HL', 'HL', 7, 6, 7, null, null],
    ['2025-2026', 11, 'manual-tok', 'Theory of Knowledge', null, 'A', 'B', null, null, null],
  ]);
  const preview = validateIbWorkbook(workbook, record);
  assert.deepEqual(preview.issues, []);
  assert.deepEqual(record, original, 'preview never mutates the live source');
  assert.equal(preview.record.revision, 3);
  assert.equal(preview.record.notes, original.record.notes);
  assert.equal(preview.record.graduationDate, original.record.graduationDate);
  const year = preview.record.years.find(row => row.academicYear === '2026-2027');
  assert.deepEqual(year.credits, original.record.years[0].credits);
  assert.deepEqual(year.bilingual, original.record.years[0].bilingual);
  assert.deepEqual(year.ibSubjects[1], original.record.years[0].ibSubjects[1]);
  assert.equal(year.ibSubjects[0].subjectCode, 'math');
  assert.equal(year.ibSubjects[0].predictedGrade, '7');
  assert.equal(year.ibSubjects[0].term3, null);
  assert.equal(preview.record.years[0].ibSubjects[0].predictedGrade, 'A');
});

test('one bad row blocks the entire import with exact cell errors', () => {
  const workbook = dataWorkbook(source(), [
    ['2026-2027', 12, 'math', 'Mathematics', 'HL', 6],
    ['2025-2027', 10, 'bad code', '', 'XX', 8, 'A+', 2.25, 'NaN', 'PASS'],
  ]);
  const preview = validateIbWorkbook(workbook, source());
  assert.equal(preview.record, null);
  assert.equal(preview.rows.length, 1);
  for (const [cell, key] of [['A3', 'year'], ['B3', 'grade'], ['C3', 'code'], ['D3', 'name'], ['E3', 'level'],
    ['F3', 'mark'], ['G3', 'mark'], ['H3', 'mark'], ['I3', 'mark'], ['J3', 'mark']]) issue(preview, key, cell);
});

test('duplicate subjects and conflicting grades cannot overwrite another row or change a historical grade', () => {
  const workbook = dataWorkbook(source(), [
    ['2026-2027', 12, 'math', 'Mathematics', 'HL', 6],
    ['2026-2027', 11, 'MATH', 'Math duplicate', 'SL', 5],
  ]);
  const preview = validateIbWorkbook(workbook, source());
  assert.equal(preview.record, null);
  issue(preview, 'duplicate', 'C3'); issue(preview, 'gradeConflict', 'B3');
});

for (const [name, value] of Object.entries({ formula: { formula: '1+5', result: 6 }, error: { error: '#VALUE!' },
  hyperlink: { text: '6', hyperlink: 'https://example.org' }, date: new Date('2026-01-01'), boolean: true,
  richText: { richText: [{ text: '6' }] } })) {
  test(`${name} cells are rejected even when they display a valid grade`, () => {
    const workbook = dataWorkbook(); workbook.getWorksheet('IB Subjects').getCell('G2').value = value;
    const preview = validateIbWorkbook(workbook, source());
    assert.equal(preview.record, null); issue(preview, 'literal', 'G2');
    assert.equal(preview.rows.length, 0, 'invalid cells must not be shown as blank valid results in the preview');
  });
}

test('merged cells, renamed columns, additional sheets and out-of-range data are rejected', () => {
  for (const [change, key] of [
    [book => book.getWorksheet('IB Subjects').mergeCells('F2:G2'), 'literal'],
    [book => book.getWorksheet('IB Subjects').getCell('A1').value = 'Year', 'headers'],
    [book => book.addWorksheet('Extra data'), 'structure'],
    [book => book.getWorksheet('IB Subjects').getCell('K2').value = 'hidden extra data', 'limits'],
    [book => book.getWorksheet('IB Subjects').getCell('A602').value = '2026-2027', 'limits'],
  ]) {
    const workbook = dataWorkbook(); change(workbook);
    const preview = validateIbWorkbook(workbook, source());
    assert.equal(preview.record, null); issue(preview, key);
  }
});

test('a workbook for another student or an older revision is blocked', () => {
  for (const [cell, value, key] of [['B2', 999, 'studentMismatch'], ['B3', 'another.student', 'studentMismatch'],
    ['B4', 2, 'stale'], ['B1', 'Unknown template', 'structure']]) {
    const workbook = dataWorkbook(); workbook.getWorksheet('Instructions').getCell(cell).value = value;
    const preview = validateIbWorkbook(workbook, source());
    assert.equal(preview.record, null); issue(preview, key);
  }
});

test('empty workbooks and level-only rows are blocked while legitimate mark boundaries and blanks are accepted', () => {
  issue(validateIbWorkbook(dataWorkbook(source(), []), source()), 'empty');
  issue(validateIbWorkbook(dataWorkbook(source(), [['2026-2027', 12, 'math', 'Math', 'HL']]), source()), 'marksRequired');
  for (const mark of [1, 7, 'A', 'E', 'Pass', 'Fail']) {
    const preview = validateIbWorkbook(dataWorkbook(source(), [['2026-2027', 12, 'math', 'Math', null, mark]]), source());
    assert.deepEqual(preview.issues, []); assert.equal(preview.record.years[0].ibSubjects[0].predictedGrade, String(mark));
  }
  for (const mark of [0, 8, -1, 1.5, '6/7', 'N/A', 'pass']) {
    const preview = validateIbWorkbook(dataWorkbook(source(), [['2026-2027', 12, 'math', 'Math', null, mark]]), source());
    assert.equal(preview.record, null); issue(preview, 'mark', 'F2');
  }
});

test('the merged payload cannot exceed the per-year or total-year limits', () => {
  const rows = Array.from({ length: 31 }, (_, index) => ['2026-2027', 12, `manual-${index}`, `Subject ${index}`, 'HL', 6]);
  issue(validateIbWorkbook(dataWorkbook(source(), rows), source()), 'limits');
  const years = Array.from({ length: 21 }, (_, index) => [`${2000 + index}-${2001 + index}`, 11, 'math', 'Math', 'HL', 6]);
  issue(validateIbWorkbook(dataWorkbook(source(), years), source()), 'limits');
});

test('an oversized but otherwise valid payload is blocked before the save API request', () => {
  const record = source(); record.record.years = [];
  const rows = Array.from({ length: 600 }, (_, index) => {
    const start = 2000 + Math.floor(index / 30);
    return [`${start}-${start + 1}`, 11, `manual-${index}`.padEnd(100, 'x'), 'Subject '.padEnd(255, 'x'), 'HL', 7, 7, 7, 7, 7];
  });
  const preview = validateIbWorkbook(dataWorkbook(record, rows), record);
  assert.equal(preview.record, null); issue(preview, 'payloadSize');
});

test('a student with no saved IB record can import a new senior year without copying junior marks', async () => {
  const record = source(); delete record.record;
  record.years[0].grades[0].gradeLevel = '8';
  const blank = await readIbExcel(await bufferOf(template(record)), record);
  issue(blank, 'empty');
  const preview = validateIbWorkbook(dataWorkbook(record, [['2029-2030', 11, 'manual-biology', 'Biology', 'HL', 6]]), record);
  assert.deepEqual(preview.issues, []);
  assert.equal(preview.record.revision, 0);
  assert.equal(preview.record.years.length, 1);
  assert.equal(preview.record.years[0].academicYear, '2029-2030');
});

test('archive bounds reject garbage, truncated files, oversized files and excessive uncompressed content before parsing', async () => {
  assert.equal(isBoundedXlsx(new ArrayBuffer(0)), false);
  assert.equal(isBoundedXlsx(new ArrayBuffer(10 * 1024 * 1024 + 1)), false);
  const buffer = await bufferOf(dataWorkbook()), view = new DataView(buffer);
  const end = buffer.byteLength - 22, offset = view.getUint32(end + 16, true);
  view.setUint32(offset + 24, 51 * 1024 * 1024, true);
  assert.equal(isBoundedXlsx(buffer), false);
  await assert.rejects(() => readIbExcel(buffer, source()));
});

function componentFixture() {
  const saved = [], emitted = [], destroyCallbacks = [];
  const component = Object.assign(Object.create(IbTranscriptImportComponent.prototype), {
    source: source(), preview: signal(null), error: signal(''), fileName: signal(''), downloading: signal(false),
    parsing: signal(false), saving: signal(false), needsReload: signal(false),
    destroyRef: { destroyed: false, onDestroy: callback => { destroyCallbacks.push(callback); return () => {}; } },
    language: { t: key => key },
    dialog: () => ({ nativeElement: { close: () => emitted.push('close') } }),
    closed: { emit: value => emitted.push(['closed', value]) }, imported: { emit: () => emitted.push('imported') },
    service: { saveRecord: (id, record) => { saved.push({ id, record }); return of({ ...record, revision: 4 }); } },
  });
  return { component, saved, emitted };
}

test('file selection validates without saving and a subsequent invalid upload clears the valid preview', async () => {
  const { component, saved } = componentFixture(), buffer = await bufferOf(dataWorkbook());
  const input = { files: [{ name: 'results.xlsx', size: buffer.byteLength, arrayBuffer: async () => buffer }], value: 'results.xlsx' };
  await component.selectFile({ target: input });
  assert.equal(input.value, ''); assert.ok(component.preview().record); assert.equal(saved.length, 0);
  input.files = [{ name: 'results.csv', size: 10 }];
  await component.selectFile({ target: input });
  assert.equal(component.preview(), null); assert.equal(component.error(), 'transcript.import.fileError');
  component.save(); assert.equal(saved.length, 0);
});

test('saving uses the validated full payload once and emits success only after the server responds', () => {
  const { component, saved, emitted } = componentFixture();
  component.preview.set(validateIbWorkbook(dataWorkbook(), component.source));
  const request = new Subject();
  component.service.saveRecord = (id, record) => { saved.push({ id, record }); return request; };
  component.save(); component.save(); component.dismiss();
  assert.equal(saved.length, 1); assert.equal(saved[0].id, 4253); assert.equal(saved[0].record.notes, 'Keep notes');
  assert.deepEqual(emitted, []); assert.equal(component.saving(), true);
  request.next({ revision: 4 }); request.complete();
  assert.deepEqual(emitted, ['close', 'imported']); assert.equal(component.saving(), false);
});

for (const [name, status, body, detail] of [
  ['transcript rule message', 400, { message: 'IB marks must be 1–7, A–E, Pass or Fail; levels must be HL or SL.' },
    'IB marks must be 1–7, A–E, Pass or Fail; levels must be HL or SL.'],
  ['PascalCase message', 400, { Message: 'Each academic year may occur once.' }, 'Each academic year may occur once.'],
  ['ASP.NET field errors', 400, { title: 'One or more validation errors occurred.', message: 'Validation failed.', errors: {
    'Years[0].IbSubjects[0].Term1': ['Term 1 must be a valid IB mark.', 'Term 1 must be a valid IB mark.'],
    'Years[0].GradeLevel': ['IB entries require grade 11 or 12.'],
  } }, 'Years[0].IbSubjects[0].Term1: Term 1 must be a valid IB mark.\nYears[0].GradeLevel: IB entries require grade 11 or 12.'],
  ['validation error list', 422, { errors: ['Subject names are required.', 'Subject codes must be unique.'] },
    'Subject names are required.\nSubject codes must be unique.'],
  ['PascalCase field errors', 400, { Errors: { SubjectName: ['A subject name is required.'] } }, 'SubjectName: A subject name is required.'],
  ['problem details', 422, { detail: 'The imported transcript contains duplicate subject codes.' },
    'The imported transcript contains duplicate subject codes.'],
]) {
  test(`backend ${name} is shown and the rejected preview remains available`, () => {
    const { component, emitted } = componentFixture();
    const dictionary = JSON.parse(readFileSync(`${__dirname}/../public/assets/i18n/en.json`, 'utf8'));
    component.language = { t: key => dictionary[key] || key };
    const preview = validateIbWorkbook(dataWorkbook(), component.source);
    component.preview.set(preview);
    component.service.saveRecord = () => throwError(() => ({ status, error: body }));
    component.save();
    assert.equal(component.error(), `Import rejected. No changes were saved.\n${detail}`);
    assert.equal(component.preview(), preview);
    assert.equal(component.needsReload(), false);
    assert.equal(component.saving(), false);
    assert.deepEqual(emitted, [], 'a rejected request must not close the dialog or emit success');
  });
}

test('unexpected response bodies and server failures use the friendly fallback without displaying objects or diagnostics', () => {
  const { component, emitted } = componentFixture();
  component.preview.set(validateIbWorkbook(dataWorkbook(), component.source));
  for (const [status, body] of [[400, null], [400, '<html>Bad Gateway</html>'], [400, []],
    [400, { errors: { field: [null, { message: 'not a string' }, 42] }, message: { invalid: true } }],
    [500, { message: 'Internal database exception details' }], [0, { message: 'Network failure' }]]) {
    component.service.saveRecord = () => throwError(() => ({ status, error: body }));
    component.save();
    assert.equal(component.error(), 'transcript.import.saveError');
    assert.equal(component.saving(), false);
  }
  assert.deepEqual(emitted, []);
});

test('a corrected upload clears the backend error and can be saved', async () => {
  const { component, saved, emitted } = componentFixture();
  component.language = { t: key => key === 'transcript.import.validationError' ? 'Rejected: {message}' : key };
  component.preview.set(validateIbWorkbook(dataWorkbook(), component.source));
  component.service.saveRecord = () => throwError(() => ({ status: 400, error: { message: 'Invalid subject information.' } }));
  component.save();
  assert.equal(component.error(), 'Rejected: Invalid subject information.');
  const buffer = await bufferOf(dataWorkbook());
  await component.selectFile({ target: { files: [{ name: 'corrected.xlsx', size: buffer.byteLength, arrayBuffer: async () => buffer }], value: 'corrected.xlsx' } });
  assert.equal(component.error(), ''); assert.ok(component.preview().record);
  component.service.saveRecord = (id, record) => { saved.push({ id, record }); return of({ revision: 4 }); };
  component.save();
  assert.equal(saved.length, 1); assert.deepEqual(emitted, ['close', 'imported']);
});

test('server conflicts block retries and closing requests a fresh transcript; permission is checked before save', () => {
  const { component, saved, emitted } = componentFixture();
  component.preview.set(validateIbWorkbook(dataWorkbook(), component.source));
  component.source.canEditRecord = false; component.save(); assert.equal(saved.length, 0);
  component.source.canEditRecord = true;
  let calls = 0;
  component.service.saveRecord = () => { calls++; return throwError(() => ({ status: 409 })); };
  component.save(); component.save();
  assert.equal(calls, 1); assert.equal(component.needsReload(), true);
  assert.equal(component.error(), 'transcript.import.conflict');
  component.dismiss(); assert.deepEqual(emitted, ['close', ['closed', true]]);
});

test('a network failure keeps the preview available for retry and cancel never saves it', () => {
  const { component, saved, emitted } = componentFixture();
  component.preview.set(validateIbWorkbook(dataWorkbook(), component.source));
  component.dismiss(); assert.equal(saved.length, 0);
  assert.deepEqual(emitted, ['close', ['closed', false]]);
  emitted.length = 0;
  component.service.saveRecord = () => throwError(() => ({ status: 0 }));
  component.save();
  assert.equal(component.error(), 'transcript.import.saveError');
  assert.equal(component.needsReload(), false); assert.ok(component.preview().record);
  assert.equal(component.saving(), false); assert.deepEqual(emitted, []);
  component.service.saveRecord = () => of({ revision: 4 });
  component.save(); assert.deepEqual(emitted, ['close', 'imported']);
});

test('the transcript page snapshots the selected student and protects navigation during import', () => {
  const record = source(), messages = [];
  const component = Object.assign(Object.create(StudentTranscriptComponent.prototype), {
    ibImportSource: signal(null), editDraft: signal(null), savingRecord: signal(false), resetSaving: signal(false),
    exporting: signal(false), loading: signal(false), activeTranscriptType: signal('ib'), pendingTranscriptReload: false,
    toast: { error: value => messages.push(value), success: value => messages.push(value) }, t: key => key,
    reload: () => messages.push('reload'),
  });
  component.openIbImport(record);
  assert.deepEqual(component.ibImportSource(), record); assert.notEqual(component.ibImportSource(), record);
  assert.equal(component.canLeaveTranscript(), false);
  component.ibImported();
  assert.equal(component.ibImportSource(), null);
  assert.deepEqual(messages, ['transcript.import.finish', 'reload', 'transcript.import.saved']);
  assert.equal(component.canLeaveTranscript(), true);
});

test('every import message exists in English and Vietnamese', () => {
  const files = ['ib-transcript-excel.ts', 'ib-transcript-import.component.ts', 'student-transcript.component.ts'];
  const keys = new Set(files.flatMap(file => [...readFileSync(`${__dirname}/../src/app/transcripts/${file}`, 'utf8')
    .matchAll(/['"](transcript\.import\.[a-zA-Z]+)['"]/g)].map(match => match[1])));
  for (const language of ['en', 'vi']) {
    const dictionary = JSON.parse(readFileSync(`${__dirname}/../public/assets/i18n/${language}.json`, 'utf8'));
    for (const key of keys) assert.ok(dictionary[key], `${language}: ${key}`);
  }
});
