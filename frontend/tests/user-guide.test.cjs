const assert = require('node:assert/strict');
const { test } = require('node:test');
const { readFileSync } = require('node:fs');
const ts = require('typescript');
require('@angular/compiler');
require.extensions['.ts'] = (loaded, filename) => loaded._compile(ts.transpileModule(readFileSync(filename, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true },
}).outputText, filename);
const { of, Subject } = require('rxjs');
const { createEnvironmentInjector, runInInjectionContext, signal } = require('@angular/core');
const { HttpClient } = require('@angular/common/http');
const { UserGuideComponent } = require('../src/app/user-guide/user-guide.component.ts');
const { UserGuideService } = require('../src/app/user-guide/user-guide.service.ts');
const { filterChapters, guideDraftError, safeGuideLink } = require('../src/app/user-guide/user-guide-content.ts');
const { userGuideEditGuard } = require('../src/app/user-guide/user-guide-edit.guard.ts');
const { BASE_PATH } = require('../src/app/api/variables.ts');
const chapters = [
  { id: 'start', title: 'Bắt đầu', content: { ops: [{ insert: 'Tìm học sinh\n' }] } },
  { id: 'pipeline', title: 'Dữ liệu', content: { ops: [{ insert: 'Canvas ETL và kho dữ liệu\n' }] } },
];
const manual = { language: 'vi', revision: 0, canEdit: true, chapters, updatedAtUtc: null, updatedBy: null };
function component(service = {}) {
  const changes = new Subject();
  const language = { t: key => key, language: signal('vi'), changes,
    use: value => { language.language.set(value); changes.next(value); } };
  const editor = new UserGuideComponent({ load: value => of({ ...structuredClone(manual), language: value }), ...service }, language);
  editor.ngOnInit();
  return editor;
}

test('guide search matches Vietnamese titles and body without accents', () => {
  assert.deepEqual(filterChapters(chapters, 'bat dau').map(row => row.id), ['start']);
  assert.deepEqual(filterChapters(chapters, 'hoc sinh').map(row => row.id), ['start']);
  assert.deepEqual(filterChapters(chapters, 'etl').map(row => row.id), ['pipeline']);
});

test('reader cannot enter edit mode or submit changes', () => {
  let calls = 0;
  const page = component({ load: () => of({ ...manual, canEdit: false }), save: () => { calls++; return of(manual); } });
  page.startEditing(); page.save();
  assert.equal(page.editing(), false);
  assert.equal(calls, 0);
});

test('draft title/content edits stay local until save and the response becomes the shared version', () => {
  let sent;
  const page = component({ save: (lang, revision, rows) => {
    sent = { lang, revision, rows };
    return of({ ...manual, revision: 1, chapters: structuredClone(rows) });
  } });
  page.startEditing();
  page.updateChapter({ title: 'Welcome' });
  page.updateContent({ ops: [{ insert: 'A school-specific welcome\n', attributes: { bold: true } }] });
  assert.equal(page.manual().chapters[0].title, 'Bắt đầu');
  assert.equal(page.dirty(), true);
  page.save();
  assert.equal(sent.lang, 'vi'); assert.equal(sent.revision, 0);
  assert.equal(sent.rows[0].title, 'Welcome');
  assert.equal(page.editing(), false); assert.equal(page.success(), true);
  assert.equal(page.manual().revision, 1);
});

test('topic additions require content and reorder the draft without changing the published manual', () => {
  const page = component(); page.startEditing(); page.addChapter();
  assert.equal(page.draft().length, 3);
  assert.equal(guideDraftError(page.draft()), 'guide.contentRequired');
  page.updateContent({ ops: [{ insert: 'New instructions\n' }] });
  const id = page.selectedId();
  page.moveChapter(-1);
  assert.equal(page.draft()[1].id, id);
  assert.equal(page.manual().chapters.length, 2);
  assert.equal(guideDraftError(page.draft()), null);
});

test('concurrent-save errors keep the draft and pending saves cannot be submitted twice', () => {
  const pending = new Subject(); let calls = 0;
  const page = component({ save: () => { calls++; return pending; } });
  page.startEditing(); page.updateChapter({ title: 'Updated' });
  page.save(); page.save();
  assert.equal(calls, 1); assert.equal(page.canLeaveGuide(), false);
  pending.error({ status: 409 });
  assert.equal(page.error(), 'guide.conflict');
  assert.equal(page.dirty(), true); assert.equal(page.draft()[0].title, 'Updated');
});

test('language switching and navigation protect unsaved drafts', () => {
  const originalWindow = global.window;
  const page = component(); page.startEditing(); page.updateChapter({ title: 'Changed' });
  try {
    global.window = { confirm: () => false };
    page.language.use('en');
    assert.equal(page.guideLanguage(), 'vi');
    assert.equal(page.language.language(), 'vi');
    assert.equal(userGuideEditGuard(page), false);
    page.discard(); assert.equal(page.editing(), true);
    global.window.confirm = () => true;
    page.discard(); assert.equal(page.editing(), false);
    assert.equal(userGuideEditGuard(page), true);
  } finally { global.window = originalWindow; }
});

test('guide follows the main app language and stops observing it when closed', () => {
  const loads = [];
  const page = component({ load: language => { loads.push(language); return of({ ...structuredClone(manual), language }); } });
  page.selectChapter('pipeline');
  page.language.use('en');
  assert.deepEqual(loads, ['vi', 'en']);
  assert.equal(page.manual().language, 'en');
  assert.equal(page.guideLanguage(), 'en');
  assert.equal(page.selectedId(), 'pipeline');
  page.ngOnDestroy();
  page.language.use('vi');
  assert.deepEqual(loads, ['vi', 'en']);
});

test('safe links exclude executable URLs and guide content uses plain text inserts', () => {
  for (const url of ['javascript:alert(1)', 'data:text/html,hello', '//evil.example', '/\\evil.example']) assert.equal(safeGuideLink(url), false);
  for (const url of ['https://school.example', 'mailto:help@school.example', '/students']) assert.equal(safeGuideLink(url), true);
  assert.equal(guideDraftError([{ ...chapters[0], content: { ops: [{ insert: ' \n' }] } }]), 'guide.contentRequired');
});

test('guide API requests include the selected language and revision without UI-only authority fields', () => {
  let request;
  const injector = createEnvironmentInjector([
    { provide: HttpClient, useValue: { put: (url, body) => { request = { url, body }; return of(manual); } } },
    { provide: BASE_PATH, useValue: 'http://test' },
  ]);
  try {
    runInInjectionContext(injector, () => new UserGuideService().save('en', 4, chapters).subscribe());
    assert.deepEqual(request, { url: 'http://test/api/user-manual/en', body: { revision: 4, chapters } });
  } finally { injector.destroy(); }
});
