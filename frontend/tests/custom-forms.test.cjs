const assert = require('node:assert/strict');
const { test } = require('node:test');
const { readFileSync } = require('node:fs');
const path = require('node:path');
const ts = require('typescript');
require('@angular/compiler');
const { of } = require('rxjs');

require.extensions['.ts'] = (loaded, filename) => loaded._compile(ts.transpileModule(readFileSync(filename, 'utf8'), {
  compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2022, experimentalDecorators: true },
}).outputText, filename);

const { sectionPath, reachableQuestionIds, clearHiddenAnswers } = require('../src/app/custom-forms/form-path.ts');
const { formatFormDate, vietnamDateInput, vietnamDateToUtc } = require('../src/app/custom-forms/form-date.ts');
const { internationalPhone } = require('../src/app/custom-forms/form-phone.ts');
const { PublicFormComponent } = require('../src/app/custom-forms/public-form.component.ts');
const { FormBuilderComponent } = require('../src/app/custom-forms/form-builder.component.ts');
const migration = readFileSync(path.join(__dirname, '../../backend/OlympiaStudent360.Api/Migrations/20261214090000_MatchStudentHealthFormToSchoolReference.cs'), 'utf8');
const template = JSON.parse(migration.match(/DefinitionJson = """\s*([\s\S]*?)\s*""";/)[1]);
const form = () => structuredClone(template);
const language = { t: key => key, language: () => 'vi' };

function healthAnswers(allergies = 'no', activity = 'no', meals = 'no') {
  return {
    health_school_level: template.sections[0].questions[0].options[0],
    health_date_of_birth: '2015-01-01', health_gender: 'Nam / Male',
    health_changed: template.sections[1].questions[0].options[1],
    health_allergies: allergies === 'yes' ? 'Có/ Yes' : 'Không/ No',
    health_activity: activity === 'yes' ? 'Có/ Yes' : 'Không/ No',
    health_meals: meals === 'yes' ? 'Có/ Yes' : 'Không/ No',
  };
}

test('school reference has exactly 11 questions, no name or class, and optional detail fields', () => {
  const questions = template.sections.flatMap(s => s.questions);
  assert.equal(questions.length, 11);
  assert.deepEqual(questions.slice(0, 3).map(q => [q.type, q.required]), [['multipleChoice', true], ['date', true], ['multipleChoice', true]]);
  assert.equal(questions.filter(q => q.required).length, 7);
  assert.ok(questions.filter(q => q.id.endsWith('_detail') || q.id === 'health_other').every(q => !q.required && q.type === 'shortText'));
  assert.ok(questions.every(q => !/full name|class\./i.test(q.label)));
});

test('required branching question reveals its path immediately after an answer', () => {
  const section = form().sections[1];
  assert.deepEqual(sectionPath(section, {}).questions.map(q => q.id), ['health_changed']);
  assert.equal(sectionPath(section, {}).pending, true);
  const answers = { health_changed: section.questions[0].options[1] };
  assert.deepEqual(sectionPath(section, answers).questions.map(q => q.id), ['health_changed', 'health_allergies']);
  answers.health_allergies = 'Có/ Yes';
  assert.deepEqual(sectionPath(section, answers).questions.map(q => q.id), ['health_changed', 'health_allergies', 'health_allergies_detail', 'health_activity']);
});

test('no changes skips every later health question and removes previously entered health data', () => {
  const definition = form();
  const answers = { ...healthAnswers('yes', 'yes', 'yes'), health_allergies_detail: 'old detail', health_other: 'old note' };
  answers.health_changed = definition.sections[1].questions[0].options[0];
  clearHiddenAnswers(definition, answers);
  assert.deepEqual(Object.keys(answers).sort(), ['health_changed', 'health_date_of_birth', 'health_gender', 'health_school_level']);
  assert.equal(sectionPath(definition.sections[1], answers).nextSectionId, '__submit');
});

for (const allergies of ['yes', 'no']) for (const activity of ['yes', 'no']) for (const meals of ['yes', 'no']) {
  test('reference path: allergies=' + allergies + ', activity=' + activity + ', meals=' + meals, () => {
    const visible = reachableQuestionIds(form(), healthAnswers(allergies, activity, meals));
    assert.equal(visible.has('health_allergies_detail'), allergies === 'yes');
    assert.equal(visible.has('health_activity_detail'), activity === 'yes');
    assert.equal(visible.has('health_meals_detail'), meals === 'yes');
    assert.equal(visible.has('health_other'), true);
  });
}

test('changing Yes to No clears only the skipped detail answer', () => {
  const answers = { ...healthAnswers('yes', 'yes', 'yes'), health_allergies_detail: 'allergy', health_activity_detail: 'activity', health_meals_detail: 'meal' };
  answers.health_allergies = 'Không/ No';
  clearHiddenAnswers(form(), answers);
  assert.equal(answers.health_allergies_detail, undefined);
  assert.equal(answers.health_activity_detail, 'activity');
  assert.equal(answers.health_meals_detail, 'meal');
});

test('legacy section routing still renders all questions and follows the selected section', () => {
  const definition = form();
  const q = definition.sections[1].questions[0];
  q.branchingMode = 'section';
  q.branches = [{ value: q.options[0], targetSectionId: '__submit' }];
  const result = sectionPath(definition.sections[1], { [q.id]: q.options[0] });
  assert.deepEqual(result.questions.map(q => q.id), ['health_changed', 'health_allergies']);
  // The next question is an immediate branch and waits for its own answer.
  assert.equal(result.nextSectionId, '__submit');
  const legacy = { ...definition.sections[0], questions: [q, definition.sections[0].questions[1]] };
  assert.equal(sectionPath(legacy, { [q.id]: q.options[0] }).questions.length, 2);
});

test('public form and builder preview share the same visible path and clear hidden answers', () => {
  const publicForm = new PublicFormComponent({}, {}, language);
  publicForm.verified.set({ form: { definition: form() } });
  publicForm.currentIndex.set(1);
  const builder = new FormBuilderComponent({}, {}, {}, language, {});
  builder.model.definition = form();
  builder.previewSectionIndex.set(1);
  for (const answers of [{}, healthAnswers(), healthAnswers('yes', 'yes', 'yes')]) {
    publicForm.answers = structuredClone(answers);
    builder.previewAnswers = structuredClone(answers);
    assert.deepEqual(publicForm.visibleQuestions(publicForm.currentSection()), builder.previewVisibleQuestions(builder.previewCurrentSection()));
  }
  publicForm.answers.health_allergies_detail = 'stale';
  publicForm.answers.health_allergies = 'Không/ No';
  publicForm.answerChanged();
  assert.equal(publicForm.answers.health_allergies_detail, undefined);
});

test('builder supports routes within one section and keeps renamed/deleted options consistent', () => {
  const builder = new FormBuilderComponent({}, {}, {}, language, {});
  builder.model.definition = { sections: [form().sections[1]] };
  const section = builder.model.definition.sections[0], q = section.questions[0];
  builder.setBranch(q, q.options[1], 'question:health_allergies');
  assert.equal(builder.branchTarget(q, q.options[1]), 'question:health_allergies');
  builder.renameOption(q, 1, 'Updated answer');
  assert.equal(q.branches.find(b => b.targetQuestionId === 'health_allergies').value, 'Updated answer');
  builder.removeQuestion(section, 1);
  assert.ok(q.branches.every(b => b.targetQuestionId !== 'health_allergies'));
  builder.removeOption(q, 0);
  assert.equal(q.branches.length, 0);
});

test('public lookup sends national phone entry with the separate default +84 code', () => {
  let lookup;
  const publicForm = new PublicFormComponent({}, { lookupStudents: (...args) => { lookup = args; return of([]); } }, language);
  publicForm.publicId = 'health';
  publicForm.studentPhone = '090 123 4567';
  publicForm.verifyStudent();
  assert.deepEqual(lookup, ['health', '', '+84901234567']);
});

test('Vietnam timestamps are correct for UTC with and without an offset, regardless of browser timezone', () => {
  const previous = process.env.TZ;
  try {
    for (const timezone of ['UTC', 'Asia/Ho_Chi_Minh', 'America/Los_Angeles']) {
      process.env.TZ = timezone;
      assert.equal(formatFormDate('2026-12-14T07:34:00', 'en'), '14 Dec 2026, 14:34');
      assert.equal(formatFormDate('2026-12-14T07:34:00Z', 'en'), '14 Dec 2026, 14:34');
      assert.equal(formatFormDate('2026-12-14T14:34:00+07:00', 'en'), '14 Dec 2026, 14:34');
      assert.equal(vietnamDateInput('2026-12-14T18:34:00'), '2026-12-15T01:34');
      assert.equal(vietnamDateToUtc('2026-12-15T01:34'), '2026-12-14T18:34:00.000Z');
    }
  } finally { if (previous == null) delete process.env.TZ; else process.env.TZ = previous; }
  assert.equal(formatFormDate('invalid', 'vi'), '—');
  assert.equal(vietnamDateInput(null), '');
  assert.equal(vietnamDateToUtc(''), null);
});

test('phone input accepts domestic numbers, pasted international numbers and other calling codes', () => {
  assert.equal(internationalPhone('0901234567', '+84'), '+84901234567');
  assert.equal(internationalPhone('901234567', '+84'), '+84901234567');
  assert.equal(internationalPhone('+84 (90) 123-4567', '+84'), '+84901234567');
  assert.equal(internationalPhone('0084 90 123 4567', '+84'), '+84901234567');
  assert.equal(internationalPhone('202 555 0123', '+1'), '+12025550123');
  assert.equal(internationalPhone('', '+84'), '');
});

global.scrollTo = () => {};

function previewWith(definition = form()) {
  const builder = new FormBuilderComponent({}, {}, {}, language, {});
  builder.model.definition = definition;
  return builder;
}

function publicWith(definition = form()) {
  let submissions = 0;
  const component = new PublicFormComponent({}, {
    submit: () => { submissions++; return of({ message: 'Recorded' }); },
  }, language);
  component.verified.set({ accessToken: 'test', form: { definition } });
  return { component, submissions: () => submissions };
}

test('preview cannot advance with empty or partially completed required student fields', () => {
  const builder = previewWith();
  builder.previewNext();
  assert.equal(builder.previewSectionIndex(), 0);
  assert.match(builder.previewError(), /Cấp học/);
  builder.previewAnswers = { health_school_level: 'Mầm non /Kindergarten', health_gender: 'Nam / Male' };
  builder.previewNext();
  assert.equal(builder.previewSectionIndex(), 0);
  assert.match(builder.previewError(), /Ngày sinh/);
});

test('preview blocks every unanswered required branch and permits a fully completed path', () => {
  const builder = previewWith();
  builder.previewAnswers = Object.fromEntries(Object.entries(healthAnswers()).filter(([id]) => !['health_changed', 'health_allergies', 'health_activity', 'health_meals'].includes(id)));
  builder.previewNext();
  assert.equal(builder.previewSectionIndex(), 1);
  const health = builder.model.definition.sections[1];
  for (const id of ['health_changed', 'health_allergies', 'health_activity', 'health_meals']) {
    builder.previewNext();
    assert.equal(builder.previewSubmitted(), false);
    assert.ok(builder.previewError().includes(health.questions.find(q => q.id === id).label));
    builder.previewAnswers[id] = healthAnswers()[id];
    builder.previewAnswerChanged();
  }
  builder.previewNext();
  assert.equal(builder.previewSubmitted(), true);
  assert.equal(builder.previewError(), null);
});

test('preview final submission rechecks required fields from earlier sections', () => {
  const builder = previewWith();
  builder.previewSectionIndex.set(1);
  builder.previewAnswers = { health_changed: template.sections[1].questions[0].options[0] };
  builder.previewNext();
  assert.equal(builder.previewSubmitted(), false);
  assert.equal(builder.previewSectionIndex(), 0);
  assert.match(builder.previewError(), /Cấp học/);
});

test('public submission rechecks required fields from earlier sections before any API call', () => {
  for (const invoke of ['next', 'submit']) {
    const { component, submissions } = publicWith();
    component.currentIndex.set(1);
    component.answers = { health_changed: template.sections[1].questions[0].options[0] };
    component[invoke]();
    assert.equal(submissions(), 0);
    assert.equal(component.submitted(), false);
    assert.equal(component.currentIndex(), 0);
    assert.match(component.error(), /Cấp học/);
  }
});

test('required whitespace-only text and incomplete grid rows block preview and public navigation', () => {
  for (const [type, answer, rows] of [
    ['shortText', '   \n\t', []],
    ['paragraph', '   ', []],
    ['checkboxes', [], []],
    ['multipleChoiceGrid', { first: 'Yes', second: ' ' }, ['first', 'second']],
    ['checkboxGrid', { first: ['Yes'], second: [] }, ['first', 'second']],
  ]) {
    const question = { id: 'required', type, label: 'Required answer', required: true, options: ['Yes'], rows, columns: ['Yes'], branches: [] };
    const definition = { sections: [{ id: 'only', title: 'Only section', questions: [question] }] };
    const preview = previewWith(definition);
    preview.previewAnswers.required = answer;
    preview.previewNext();
    assert.equal(preview.previewSubmitted(), false, type);
    assert.match(preview.previewError(), /Required answer/, type);
    const { component, submissions } = publicWith(definition);
    component.answers.required = answer;
    component.next();
    assert.equal(submissions(), 0, type);
    assert.match(component.error(), /Required answer/, type);
  }
});

test('required hidden follow-ups do not block a completed no-change path', () => {
  const definition = form();
  for (const q of definition.sections[1].questions.slice(1)) q.required = true;
  const answers = { ...healthAnswers(), health_changed: definition.sections[1].questions[0].options[0] };
  const builder = previewWith(definition);
  builder.previewAnswers = structuredClone(answers);
  builder.previewNext();
  builder.previewNext();
  assert.equal(builder.previewSubmitted(), true);

  const { component, submissions } = publicWith(definition);
  component.answers = structuredClone(answers);
  component.currentIndex.set(1);
  component.next();
  assert.equal(submissions(), 1);
  assert.equal(component.submitted(), true);
});

test('preview applies the same validation pattern as the public form and resets errors on restart', () => {
  const question = { id: 'code', type: 'shortText', label: 'Code', required: true, validationPattern: '^[0-9]{3}$', validationMessage: 'Enter three digits', options: [], rows: [], columns: [], branches: [] };
  const definition = { sections: [{ id: 'only', title: 'Only section', questions: [question] }] };
  const builder = previewWith(definition);
  builder.previewAnswers.code = 'abc';
  builder.previewNext();
  assert.equal(builder.previewSubmitted(), false);
  assert.equal(builder.previewError(), 'Enter three digits');
  builder.restartPreview();
  assert.equal(builder.previewError(), null);
  const { component, submissions } = publicWith(definition);
  component.answers.code = 'abc';
  component.submit();
  assert.equal(submissions(), 0);
  assert.equal(component.error(), 'Enter three digits');
});

test('a visible required follow-up blocks submission until filled in both form modes', () => {
  const definition = form();
  definition.sections[1].questions.find(q => q.id === 'health_allergies_detail').required = true;
  const builder = previewWith(definition);
  const { component, submissions } = publicWith(definition);
  builder.previewSectionIndex.set(1);
  component.currentIndex.set(1);
  builder.previewAnswers = healthAnswers('yes');
  component.answers = healthAnswers('yes');
  builder.previewNext();
  component.next();
  assert.equal(builder.previewSubmitted(), false);
  assert.equal(submissions(), 0);
  assert.match(builder.previewError(), /Chi tiết lưu ý về dị ứng/);
  assert.equal(component.error(), builder.previewError());
  builder.previewAnswers.health_allergies_detail = 'Completed detail';
  component.answers.health_allergies_detail = 'Completed detail';
  builder.previewNext();
  component.next();
  assert.equal(builder.previewSubmitted(), true);
  assert.equal(submissions(), 1);
});

test('a required zero-valued scale answer is complete', () => {
  const question = { id: 'scale', type: 'linearScale', label: 'Scale', min: 0, max: 2, required: true, options: [], rows: [], columns: [], branches: [] };
  const definition = { sections: [{ id: 'only', title: 'Only section', questions: [question] }] };
  const builder = previewWith(definition);
  builder.previewAnswers.scale = 0;
  builder.previewNext();
  assert.equal(builder.previewSubmitted(), true);
  const { component, submissions } = publicWith(definition);
  component.answers.scale = 0;
  component.next();
  assert.equal(submissions(), 1);
});
