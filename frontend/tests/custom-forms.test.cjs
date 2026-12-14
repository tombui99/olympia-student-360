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
