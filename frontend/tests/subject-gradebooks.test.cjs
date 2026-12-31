const assert = require('node:assert/strict');
const { test } = require('node:test');
const { readFileSync } = require('node:fs');
const ts = require('typescript');
require('@angular/compiler');
const { createEnvironmentInjector, runInInjectionContext } = require('@angular/core');
const { HttpClient } = require('@angular/common/http');
const { of } = require('rxjs');
require.extensions['.ts'] = (loaded, filename) => loaded._compile(ts.transpileModule(readFileSync(filename, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true },
}).outputText, filename);
const { SubjectGradebooksComponent } = require('../src/app/reports/subject-gradebooks.component.ts');
const { LanguageService } = require('../src/app/core/language/language.service.ts');
const { ReportExcelExportService } = require('../src/app/reports/report-excel-export.service.ts');
const { BASE_PATH } = require('../src/app/api/variables.ts');

test('gradebook pagination and Excel keep the applied filters after pending edits and retain zero scores', async () => {
  const calls = []; let exported;
  const row = {id: '1', studentId: 1, studentCode: '001', name: 'Nguyễn An', grade: '8', homeroom: '8A', courseId: '100', courseName: 'Math 8A', assignmentId: '1000', assignment: 'Task', assignmentGroup: 'HS1.1', dueAt: '2026-11-30T00:00:00Z', submittedAt: '2026-11-29T00:00:00Z', score: 0, pointsPossible: 10, letter: null, workflowState: 'graded', missing: false, late: false, excused: false};
  const injector = createEnvironmentInjector([
    {provide: BASE_PATH, useValue: 'http://test'},
    {provide: LanguageService, useValue: {language: () => 'vi'}},
    {provide: HttpClient, useValue: {post: (url, query) => { calls.push({...query}); return of({snapshotId: 12, items: [row], totalCount: 21, page: query.page, pageSize: query.pageSize, summary: {total: 21, submitted: 20, missing: 1, late: 0, excused: 0}}); }}},
    {provide: ReportExcelExportService, useValue: {collectPages: async loader => (await loader(1, 1000)).items, download: async definition => { exported = definition; }}},
  ]);
  try {
    const component = runInInjectionContext(injector, () => new SubjectGradebooksComponent());
    Object.assign(component.query, {academicYear: '2026-2027', masterClassId: 1, assessmentCategory: 'HS1.1', month: 11, weekStart: '2026-11-30'});
    component.run(1);
    component.query.assessmentCategory = 'HS3'; component.query.month = 12;
    component.run(2, true);
    await component.exportExcel();
    for (const call of calls) { assert.equal(call.assessmentCategory, 'HS1.1'); assert.equal(call.month, 11); assert.equal(call.weekStart, '2026-11-30'); }
    assert.equal(calls[1].snapshotId, 12);
    assert.equal(calls[2].snapshotId, 12);
    assert.equal(calls[1].page, 2); assert.equal(calls[2].pageSize, 1000);
    assert.equal(exported.columns.find(column => column.header === 'Điểm').value(row), 0);
    assert.equal(exported.columns.find(column => column.header === 'Mã HS').value(row), '001');
    assert.equal(component.exporting(), false);
    assert.equal(component.rowStatus({...row, excused: true, missing: true, late: true}), 'Miễn');
  } finally { injector.destroy(); }
});

test('gradebook month changes clear the week and master changes clear the selected assignment', () => {
  const injector = createEnvironmentInjector([
    {provide: BASE_PATH, useValue: ''}, {provide: LanguageService, useValue: {language: () => 'en'}},
    {provide: HttpClient, useValue: {get: () => of([])}}, {provide: ReportExcelExportService, useValue: {}},
  ]);
  try {
    const component = runInInjectionContext(injector, () => new SubjectGradebooksComponent());
    Object.assign(component.query, {academicYear: '2026-2027', month: 11, weekStart: '2026-11-30', assignmentId: 1000});
    component.periodChanged(); assert.equal(component.query.month, null); assert.equal(component.query.weekStart, null);
    component.selectGradebook('master:2'); assert.equal(component.query.masterClassId, 2); assert.equal(component.query.courseId, null); assert.equal(component.query.assignmentId, null);
    component.selectGradebook('course:100'); assert.equal(component.query.masterClassId, null); assert.equal(component.query.courseId, 100);
  } finally { injector.destroy(); }
});


test('semester pagination and Excel pin the same published snapshot and applied subject selection', async () => {
  const requests = [];
  const injector = createEnvironmentInjector([
    {provide: BASE_PATH, useValue: ''},
    {provide: LanguageService, useValue: {language: () => 'en'}},
    {provide: HttpClient, useValue: {post: (url, body) => {
      requests.push({url, body});
      if (url.includes('export=true')) return of(new Blob());
      return of({courseworkColumns: [], items: [], totalCount: 40, page: body.page, pageSize: 20,
        snapshotId: 42, reportVersion: 'applied-version', completedAtUtc: '2026-12-01T00:00:00Z'});
    }}},
    {provide: ReportExcelExportService, useValue: {}},
  ]);
  const oldDocument = global.document;
  const oldTimer = global.setTimeout;
  try {
    const view = runInInjectionContext(injector, () => new SubjectGradebooksComponent());
    view.switchView(true);
    view.selectSubjects([11, 12]);
    view.run(1);
    view.selectSubjects([14]);
    view.run(2, true);
    global.document = {createElement: () => ({click() {}})};
    global.setTimeout = callback => { callback(); };
    await view.exportExcel();
    assert.equal(requests.length, 3);
    assert.equal(requests[0].body.snapshotId, undefined);
    for (const {body} of requests.slice(1)) {
      assert.equal(body.snapshotId, 42);
      assert.equal(body.reportVersion, 'applied-version');
      assert.deepEqual(body.subjectIds, [11, 12]);
    }
    assert.match(requests[2].url, /semester[?]export=true$/);
    view.run(1);
    assert.equal(requests[3].body.snapshotId, undefined);
    assert.equal(requests[3].body.reportVersion, undefined);
    assert.deepEqual(requests[3].body.subjectIds, [14]);
  } finally {
    global.setTimeout = oldTimer;
    if (oldDocument === undefined) delete global.document;
    else global.document = oldDocument;
    injector.destroy();
  }
});
