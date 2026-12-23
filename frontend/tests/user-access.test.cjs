const assert = require('node:assert/strict');
const { test } = require('node:test');
const { readFileSync } = require('node:fs');
const ts = require('typescript');
require('@angular/compiler');
const { createEnvironmentInjector, runInInjectionContext } = require('@angular/core');
const { HttpClient } = require('@angular/common/http');
const { of, Subject, throwError } = require('rxjs');
require.extensions['.ts'] = (loaded, filename) => loaded._compile(ts.transpileModule(readFileSync(filename, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true },
}).outputText, filename);
const { UserAccessManagementComponent } = require('../src/app/admin/user-access-management.component.ts');
const { AccountManagementComponent } = require('../src/app/admin/account-management.component.ts');
const { UserAccessService } = require('../src/app/admin/user-access.service.ts');
const { BASE_PATH } = require('../src/app/api/variables.ts');
const { SubjectAccessPickerComponent } = require('../src/app/admin/subject-access-picker.component.ts');
const { SubjectOrganizationComponent } = require('../src/app/admin/subject-organization.component.ts');
const { reconcileSubjectOrganization, moveSubjects, reorderSubject } = require('../src/app/admin/subject-organization.ts');

const scopes = ['All', 'Academic', 'Health', 'Bus', 'Meals', 'Class', 'SchoolLevel', 'Grade'];
const grades = Array.from({ length: 12 }, (_, index) => String(index + 1));
const teacher = { userId: 'teacher', id: 'teacher', username: 'teacher', fullName: 'Teacher', role: 'Teacher',
  scopes: ['Grade'], accessScopes: ['Grade'], homerooms: [], schoolLevels: [], gradeLevels: ['8'] };
const language = { t: key => key };

test('access editor loads grade assignments, requires a selection and saves combined scopes', () => {
  const calls = [];
  const service = {
    load: () => of({ users: [teacher], availableScopes: scopes, availableHomerooms: ['9A'],
      availableSchoolLevels: ['Primary', 'LowerSecondary', 'UpperSecondary'], availableGradeLevels: grades }),
    update: (userId, selected, homerooms, schoolLevels, gradeLevels) => {
      calls.push({ selected, homerooms, schoolLevels, gradeLevels });
      return of({ ...teacher, scopes: selected, homerooms, schoolLevels, gradeLevels });
    },
  };
  const component = new UserAccessManagementComponent(service, language);
  component.ngOnInit();
  assert.deepEqual(component.gradeLevels(), grades);
  assert.deepEqual([...component.selectedGradeLevels()], ['8']);
  component.toggleGradeLevel('8');
  component.save();
  assert.equal(component.error(), 'access.selectGrade');
  assert.equal(calls.length, 0);
  component.toggleGradeLevel('9');
  component.toggleScope('Class');
  component.toggleHomeroom('9A');
  component.save();
  assert.deepEqual(calls[0], { selected: ['Grade', 'Class'], homerooms: ['9A'], schoolLevels: [], gradeLevels: ['9'] });
  component.toggleScope('All');
  component.save();
  assert.deepEqual(calls[1], { selected: ['All'], homerooms: [], schoolLevels: [], gradeLevels: [] });
});

test('grade permissions are included in the actual access API request', () => {
  let sent;
  const injector = createEnvironmentInjector([
    { provide: HttpClient, useValue: { put: (url, body) => { sent = { url, body }; return of(teacher); } } },
    { provide: BASE_PATH, useValue: 'http://test' },
  ]);
  try {
    runInInjectionContext(injector, () => new UserAccessService().update('teacher', ['Grade'], [], [], ['8', '9']).subscribe());
    assert.deepEqual(sent, { url: 'http://test/api/user-access/teacher',
      body: { scopes: ['Grade'], homerooms: [], schoolLevels: [], gradeLevels: ['8', '9'], subjectKeys: [] } });
  } finally { injector.destroy(); }
});

test('department assignments persist source subject keys and deputy school levels', () => {
  const calls = [];
  const departmentTeacher = { ...teacher, scopes: ['DepartmentDeputy'], schoolLevels: ['Primary'], subjectKeys: ['sis:20'] };
  const service = {
    load: () => of({ users: [departmentTeacher], availableScopes: [...scopes, 'DepartmentHead', 'DepartmentDeputy', 'UCC'],
      availableHomerooms: [], availableSchoolLevels: ['Primary'], availableGradeLevels: grades,
      availableSubjects: [{key: 'sis:20', name: 'SIS Math'}, {key: 'canvas:30', name: 'Canvas Science'}] }),
    update: (id, selected, homerooms, schoolLevels, gradeLevels, subjectKeys) => {
      calls.push({selected, schoolLevels, subjectKeys});
      return of({...departmentTeacher, scopes: selected, schoolLevels, subjectKeys});
    },
  };
  const component = new UserAccessManagementComponent(service, language);
  component.ngOnInit();
  component.toggleSubject('canvas:30');
  component.save();
  assert.deepEqual(calls[0], {selected: ['DepartmentDeputy'], schoolLevels: ['Primary'], subjectKeys: ['sis:20', 'canvas:30']});
  component.toggleScope('DepartmentHead');
  assert.equal(component.hasScope('DepartmentDeputy'), false);
  component.toggleScope('All');
  component.toggleScope('UCC');
  assert.deepEqual([...component.selectedScopes()], ['UCC']);
});

test('account editor validates grade selections and includes them in update requests', () => {
  const calls = [];
  const injector = createEnvironmentInjector([]);
  const originalWindow = globalThis.window;
  globalThis.window = { setTimeout: () => undefined };
  const service = {
    getMicrosoftLink: () => of({ enabled: false, objectId: null }),
    apiAdminUsersOptionsGet: () => of({ roles: ['Teacher'], accessScopes: scopes,
      homerooms: [], schoolLevels: ['Primary', 'LowerSecondary', 'UpperSecondary'], gradeLevels: grades }),
    apiAdminUsersIdPut: (id, body) => { calls.push(body); return of(teacher); },
    apiAdminUsersGet: () => of({ items: [], totalCount: 0, totalPages: 1 }),
  };
  try {
    const component = runInInjectionContext(injector, () => new AccountManagementComponent(service, language));
    component.loadOptions();
    component.edit(teacher);
    assert.deepEqual(component.form.gradeLevels, ['8']);
    component.toggleGradeLevel('8');
    component.save();
    assert.equal(calls.length, 0);
    component.toggleGradeLevel('9');
    component.save();
    assert.deepEqual(calls[0].gradeLevels, ['9']);
    assert.deepEqual(calls[0].accessScopes, ['Grade']);
  } finally { injector.destroy(); globalThis.window = originalWindow; }
});

test('grade controls wait for backend support during a rolling deployment', () => {
  const component = new UserAccessManagementComponent({ load: () => of({ users: [teacher],
    availableScopes: ['All', 'Class', 'SchoolLevel'], availableHomerooms: [], availableSchoolLevels: [] }) }, language);
  component.ngOnInit();
  assert.equal(component.scopes().includes('Grade'), false);
  assert.deepEqual(component.gradeLevels(), []);
});

test('access editor grants and removes Meals through the access API without changing academic access', () => {
  const requests = [];
  const academicTeacher = { ...teacher, scopes: ['Academic'], gradeLevels: [] };
  const injector = createEnvironmentInjector([
    { provide: BASE_PATH, useValue: 'http://test' },
    { provide: HttpClient, useValue: {
      get: () => of({ users: [academicTeacher], availableScopes: scopes, availableHomerooms: [], availableSchoolLevels: [] }),
      put: (url, body) => {
        requests.push({ url, body });
        return of({ ...academicTeacher, scopes: body.scopes });
      },
    } },
  ]);
  try {
    const service = runInInjectionContext(injector, () => new UserAccessService());
    const component = new UserAccessManagementComponent(service, language);
    component.ngOnInit();
    assert.ok(component.scopes().includes('Meals'));
    component.toggleScope('Meals');
    component.save();
    assert.deepEqual(requests[0], { url: 'http://test/api/user-access/teacher', body: {
      scopes: ['Academic', 'Meals'], homerooms: [], schoolLevels: [], gradeLevels: [], subjectKeys: [],
    } });
    assert.equal(component.hasScope('Meals'), true);
    component.toggleScope('Meals');
    component.save();
    assert.deepEqual(requests[1].body.scopes, ['Academic']);
    assert.equal(component.hasScope('Meals'), false);
    component.toggleScope('All');
    component.toggleScope('Meals');
    component.save();
    assert.deepEqual(requests[2].body.scopes, ['Meals']);
  } finally { injector.destroy(); }
});

test('legacy inherited permissions are checked on load and unrelated toggles leave them alone', () => {
  const saved = { ...teacher, scopes: ['Health', 'Academic', 'Bus', 'SchoolLevel', 'UCC'],
    gradeLevels: [], schoolLevels: ['UpperSecondary'] };
  const requests = [];
  const component = new UserAccessManagementComponent({
    load: () => of({ users: [saved], availableScopes: [...scopes, 'UCC', 'DataTypes', 'Behaviour', 'MentalHealth'],
      availableHomerooms: [], availableSchoolLevels: ['UpperSecondary'] }),
    update: (id, selected, homerooms, schoolLevels, gradeLevels) => {
      requests.push(selected);
      return of({ ...saved, scopes: selected, homerooms, schoolLevels, gradeLevels });
    },
  }, language);
  const checkedDataTypes = () => component.dataScopes().filter(scope => component.hasScope(scope));

  component.ngOnInit();
  const initial = ['Academic', 'Health', 'Bus', 'UCC', 'Behaviour', 'MentalHealth'];
  assert.deepEqual(checkedDataTypes(), initial);
  assert.equal(component.hasChanges(), false);

  component.toggleScope('Meals');
  assert.deepEqual(checkedDataTypes(), ['Academic', 'Health', 'Bus', 'Meals', 'UCC', 'Behaviour', 'MentalHealth']);
  component.toggleScope('Meals');
  assert.deepEqual(checkedDataTypes(), initial);
  assert.equal(component.hasChanges(), false);

  component.toggleScope('Meals');
  component.save();
  assert.deepEqual(requests[0], [...saved.scopes, 'Meals']);
  assert.equal(component.hasChanges(), false);

  component.toggleScope('MentalHealth');
  component.save();
  assert.deepEqual(checkedDataTypes(), ['Academic', 'Health', 'Bus', 'Meals', 'UCC', 'Behaviour']);
  assert.ok(requests[1].includes('DataTypes'));
  assert.ok(!requests[1].includes('MentalHealth'));
  assert.deepEqual([...component.selectedSchoolLevels()], ['UpperSecondary']);
  assert.equal(component.hasChanges(), false);
});

const subjectOptions = [
  { key: 'sis:math', name: 'Toán học' },
  { key: 'sis:advanced', name: 'Toán nâng cao' },
  { key: 'sis:literature', name: 'Ngữ văn' },
  { key: 'sis:english', name: 'Tiếng Anh' },
];
const organization = { revision: 2, groups: [
  { id: 'math', name: 'Toán · Cô Lan', subjectKeys: ['sis:advanced', 'sis:math'] },
  { id: 'languages', name: 'Ngôn ngữ', subjectKeys: ['sis:literature'] },
], ungroupedSubjectKeys: ['sis:english'] };

test('saved organization keeps manual order, retires missing subjects and appends newly synced subjects', () => {
  const result = reconcileSubjectOrganization({ ...organization, ungroupedSubjectKeys: ['sis:retired'] }, subjectOptions);
  assert.deepEqual(result.groups[0].subjectKeys, ['sis:advanced', 'sis:math']);
  assert.deepEqual(result.ungroupedSubjectKeys, ['sis:english']);
  assert.deepEqual(reconcileSubjectOrganization(result, subjectOptions), result);
  assert.equal(result.revision, 2);
});

test('bulk organization moves preserve source order and numbered ordering clamps within a group', () => {
  const moved = moveSubjects(organization, new Set(['sis:advanced', 'sis:math', 'sis:english']), 'languages');
  assert.deepEqual(moved.groups[1].subjectKeys, ['sis:literature', 'sis:advanced', 'sis:math', 'sis:english']);
  assert.deepEqual(moved.groups[0].subjectKeys, []);
  assert.deepEqual(moved.ungroupedSubjectKeys, []);
  const reordered = reorderSubject(moved, 'languages', 'sis:english', 1);
  assert.deepEqual(reordered.groups[1].subjectKeys, ['sis:english', 'sis:literature', 'sis:advanced', 'sis:math']);
  assert.deepEqual(reorderSubject(reordered, 'languages', 'sis:english', 999).groups[1].subjectKeys, moved.groups[1].subjectKeys);
  assert.equal(moveSubjects(organization, new Set(['sis:math']), 'missing'), organization);
  assert.equal(reorderSubject(organization, 'math', 'sis:math', NaN), organization);
  assert.deepEqual(organization.groups[0].subjectKeys, ['sis:advanced', 'sis:math']);
});

test('subject picker searches Vietnamese names without accents and bulk selection touches shown subjects only', () => {
  const picker = new SubjectAccessPickerComponent(language);
  picker.subjects = subjectOptions;
  picker.organization = organization;
  picker.selected = new Set(['sis:english']);
  picker.selectedChange.subscribe(keys => { picker.selected = keys; });
  picker.search = 'toan';
  assert.deepEqual(picker.visibleKeys, ['sis:advanced', 'sis:math']);
  picker.toggleSection(picker.sections[0].subjects);
  assert.deepEqual([...picker.selected], ['sis:english', 'sis:advanced', 'sis:math']);
  picker.search = 'nang cao';
  picker.selectKeys(picker.visibleKeys, false);
  assert.deepEqual([...picker.selected], ['sis:english', 'sis:math']);
  picker.search = '';
  picker.groupId = 'languages';
  assert.deepEqual(picker.visibleKeys, ['sis:literature']);
  picker.selectedOnly = true;
  assert.deepEqual(picker.visibleKeys, []);
  assert.equal(picker.selectedSubjects.length, 2);
  picker.disabled = true;
  picker.toggleSubject('sis:literature');
  assert.equal(picker.selected.has('sis:literature'), false);
});

test('removing an organization group preserves its subjects and saves layout without updating grants', () => {
  const calls = [];
  const editor = new SubjectOrganizationComponent({
    saveSubjectOrganization: body => { calls.push(body); return of({ ...body, revision: body.revision + 1 }); },
    update: () => { throw Error('Layout must never update access grants'); },
  }, language);
  editor.subjects = subjectOptions;
  editor.organization = organization;
  editor.ngOnChanges();
  assert.equal(editor.dirty, false);
  editor.removeGroup('math');
  assert.deepEqual(editor.draft.ungroupedSubjectKeys, ['sis:english', 'sis:advanced', 'sis:math']);
  assert.equal(editor.dirty, true);
  let saved;
  editor.saved.subscribe(value => { saved = value; });
  editor.save();
  assert.equal(calls.length, 1);
  assert.equal(saved.revision, 3);
  assert.equal(editor.dirty, false);
  editor.ngOnChanges();
  assert.equal(editor.success(), true);
});

test('layout save prevents double submission, preserves failed drafts and reports concurrent edits', () => {
  const pending = new Subject();
  let count = 0;
  const editor = new SubjectOrganizationComponent({ saveSubjectOrganization: () => { count++; return pending; } }, language);
  editor.subjects = subjectOptions;
  editor.organization = organization;
  editor.ngOnChanges();
  editor.reorder('math', 'sis:math', 1);
  editor.save(); editor.save();
  assert.equal(count, 1);
  pending.error({ status: 409 });
  assert.equal(editor.saving(), false);
  assert.equal(editor.error(), 'access.organizationConflict');
  assert.equal(editor.dirty, true);
  assert.deepEqual(editor.draft.groups[0].subjectKeys, ['sis:math', 'sis:advanced']);
  editor.reset();
  assert.equal(editor.dirty, false);
});

test('layout rejects empty or duplicate group names and retains drafts on network errors', () => {
  let count = 0;
  const editor = new SubjectOrganizationComponent({ saveSubjectOrganization: () => { count++; return throwError(() => ({ status: 503 })); } }, language);
  editor.subjects = subjectOptions;
  editor.organization = organization;
  editor.ngOnChanges();
  editor.renameGroup('languages', ''); editor.save();
  assert.equal(count, 0);
  assert.equal(editor.error(), 'access.groupNameError');
  editor.renameGroup('languages', 'Toán · Cô Lan'); editor.save();
  assert.equal(count, 0);
  editor.renameGroup('languages', 'Languages'); editor.save();
  assert.equal(count, 1);
  assert.equal(editor.error(), 'access.organizationSaveError');
  assert.equal(editor.draft.groups[1].name, 'Languages');
});

test('shared organization travels through a dedicated API and does not add any permission fields', () => {
  let sent;
  const injector = createEnvironmentInjector([
    { provide: HttpClient, useValue: { put: (url, body) => { sent = { url, body }; return of(body); } } },
    { provide: BASE_PATH, useValue: 'http://test' },
  ]);
  try {
    runInInjectionContext(injector, () => new UserAccessService().saveSubjectOrganization(organization).subscribe());
    assert.deepEqual(sent, { url: 'http://test/api/user-access/subject-organization', body: organization });
  } finally { injector.destroy(); }
});

test('switching teachers asks before discarding unsaved subject choices', () => {
  const component = new UserAccessManagementComponent({}, language);
  component.selectUser({ ...teacher, subjectKeys: ['sis:math'] });
  component.toggleSubject('sis:english');
  const originalWindow = globalThis.window;
  try {
    globalThis.window = { confirm: () => false };
    const other = { ...teacher, userId: 'other' };
    component.requestSelectUser(other);
    assert.equal(component.selectedUser().userId, 'teacher');
    assert.equal(component.selectedSubjects().has('sis:english'), true);
    globalThis.window.confirm = () => true;
    component.requestSelectUser(other);
    assert.equal(component.selectedUser().userId, 'other');
    assert.equal(component.hasChanges(), false);
  } finally { globalThis.window = originalWindow; }
});
