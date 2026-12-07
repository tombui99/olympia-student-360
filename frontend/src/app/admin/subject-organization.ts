import { SubjectAccessOption, SubjectGroup, SubjectOrganization } from './user-access.service';

export const emptySubjectOrganization = (): SubjectOrganization => ({ revision: 0, groups: [], ungroupedSubjectKeys: [] });

export function normalizeSubjectSearch(value: string): string {
  return value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').replace(/đ/g, 'd').replace(/Đ/g, 'D').toLocaleLowerCase().trim();
}

export function reconcileSubjectOrganization(model: SubjectOrganization, subjects: SubjectAccessOption[]): SubjectOrganization {
  const remaining = new Set(subjects.map(subject => subject.key));
  const take = (keys: string[]) => keys.filter(key => remaining.delete(key));
  const groups = model.groups.map(group => ({ ...group, subjectKeys: take(group.subjectKeys) }));
  const ungroupedSubjectKeys = [...take(model.ungroupedSubjectKeys), ...remaining];
  return { revision: model.revision, groups, ungroupedSubjectKeys };
}

export function subjectSections(model: SubjectOrganization, subjects: SubjectAccessOption[]): SubjectGroup[] {
  const layout = reconcileSubjectOrganization(model, subjects);
  return [...layout.groups, { id: '', name: '', subjectKeys: layout.ungroupedSubjectKeys }];
}

export function moveSubjects(model: SubjectOrganization, keys: Set<string>, targetId: string): SubjectOrganization {
  if (targetId && !model.groups.some(group => group.id === targetId)) return model;
  const ordered = [...model.groups.flatMap(group => group.subjectKeys), ...model.ungroupedSubjectKeys].filter(key => keys.has(key));
  const groups = model.groups.map(group => ({ ...group, subjectKeys: group.subjectKeys.filter(key => !keys.has(key)) }));
  const ungroupedSubjectKeys = model.ungroupedSubjectKeys.filter(key => !keys.has(key));
  if (targetId) groups.find(group => group.id === targetId)!.subjectKeys.push(...ordered);
  else ungroupedSubjectKeys.push(...ordered);
  return { ...model, groups, ungroupedSubjectKeys };
}

export function reorderSubject(model: SubjectOrganization, groupId: string, key: string, position: number): SubjectOrganization {
  const source = groupId ? model.groups.find(group => group.id === groupId)?.subjectKeys : model.ungroupedSubjectKeys;
  if (!source || !source.includes(key) || !Number.isFinite(position)) return model;
  const keys = source.filter(item => item !== key);
  keys.splice(Math.max(0, Math.min(keys.length, Math.trunc(position) - 1)), 0, key);
  return groupId ? { ...model, groups: model.groups.map(group => group.id === groupId ? { ...group, subjectKeys: keys } : group) }
    : { ...model, ungroupedSubjectKeys: keys };
}
