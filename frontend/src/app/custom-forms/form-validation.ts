import type { FormDefinition, FormQuestion } from './custom-forms.service';
import { reachableQuestionIds } from './form-path';

export interface FormValidationIssue {
  questionId: string;
  message: string;
}

type Translate = (key: string) => string;

function hasValue(value: unknown): boolean {
  if (value == null) return false;
  if (typeof value === 'string') return value.trim().length > 0;
  if (Array.isArray(value)) return value.length > 0;
  if (typeof value === 'object') return Object.keys(value).length > 0;
  return true; // Zero is a valid scale answer.
}

export function validateQuestions(
  questions: FormQuestion[], answers: Record<string, unknown>, t: Translate,
): FormValidationIssue | null {
  for (const question of questions) {
    const value = answers[question.id];
    const grid = question.type === 'multipleChoiceGrid' || question.type === 'checkboxGrid';
    const complete = hasValue(value) && (!grid || (
      typeof value === 'object' && value !== null && !Array.isArray(value) &&
      question.rows.every(row => hasValue((value as Record<string, unknown>)[row]))
    ));
    if (question.required && !complete) {
      return { questionId: question.id, message: `'${question.label}' ${t('publicForm.isRequired')}` };
    }
    if (!hasValue(value)) continue;
    if (['multipleChoice', 'dropdown'].includes(question.type) && !question.options.includes(value as string)) {
      return { questionId: question.id, message: `'${question.label}' ${t('publicForm.isInvalid')}` };
    }
    if (typeof value === 'string' && question.validationPattern) {
      let valid = false;
      try { valid = new RegExp(question.validationPattern).test(value); } catch { /* Invalid settings cannot pass validation. */ }
      if (!valid) return {
        questionId: question.id,
        message: question.validationMessage || `'${question.label}' ${t('publicForm.isInvalid')}`,
      };
    }
  }
  return null;
}

// Recheck the entire selected path before submitting, including earlier sections.
// Required questions on skipped branches must not prevent submission.
export function validateForm(
  definition: FormDefinition, answers: Record<string, unknown>, t: Translate,
): (FormValidationIssue & { sectionIndex: number }) | null {
  const reachable = reachableQuestionIds(definition, answers);
  for (let sectionIndex = 0; sectionIndex < definition.sections.length; sectionIndex++) {
    const questions = definition.sections[sectionIndex].questions.filter(q => reachable.has(q.id));
    const issue = validateQuestions(questions, answers, t);
    if (issue) return { ...issue, sectionIndex };
  }
  return null;
}
