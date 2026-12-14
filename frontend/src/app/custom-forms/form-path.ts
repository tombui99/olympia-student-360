import type { FormDefinition, FormQuestion, FormSection } from './custom-forms.service';

export interface SectionPath {
  questions: FormQuestion[];
  nextSectionId?: string;
  pending: boolean;
}

// Shared by the respondent form and builder preview. Legacy section routes still
// take effect at Next; immediate routes reveal the selected path as answers change.
export function sectionPath(section: FormSection, answers: Record<string, unknown>): SectionPath {
  const path: SectionPath = { questions: [], pending: false };
  for (let index = 0; index < section.questions.length; index++) {
    const question = section.questions[index];
    path.questions.push(question);
    if (!['multipleChoice', 'dropdown'].includes(question.type)) continue;
    const immediate = question.branchingMode === 'immediate' || question.branches.some(b => b.targetQuestionId);
    const answer = answers[question.id];
    if (immediate && question.required && !question.options.includes(answer as string)) {
      path.pending = true;
      break;
    }
    const branch = question.branches.find(b => b.value === answer);
    if (branch?.targetSectionId) {
      path.nextSectionId = branch.targetSectionId;
      if (immediate) break;
    }
    if (branch?.targetQuestionId) {
      const target = section.questions.findIndex(q => q.id === branch.targetQuestionId);
      if (target <= index) { path.pending = true; break; }
      index = target - 1;
    }
  }
  return path;
}

export function reachableQuestionIds(definition: FormDefinition, answers: Record<string, unknown>): Set<string> {
  const ids = new Set<string>();
  const visited = new Set<number>();
  let index = 0;
  while (index >= 0 && index < definition.sections.length && !visited.has(index)) {
    visited.add(index);
    const path = sectionPath(definition.sections[index], answers);
    path.questions.forEach(q => ids.add(q.id));
    if (path.pending || path.nextSectionId === '__submit') break;
    index = path.nextSectionId ? definition.sections.findIndex(s => s.id === path.nextSectionId) : index + 1;
  }
  return ids;
}

export function clearHiddenAnswers(definition: FormDefinition, answers: Record<string, unknown>): void {
  const visible = reachableQuestionIds(definition, answers);
  for (const id of Object.keys(answers)) if (!visible.has(id)) delete answers[id];
}
