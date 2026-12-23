export const studentPopulationScopes = ['SchoolLevel', 'Grade', 'Class'];

export function editableTeacherScopes(scopes: Iterable<string>, separate: boolean): Set<string> {
  const selection = new Set(scopes);
  if (!separate || selection.has('All') || selection.has('DataTypes')) return selection;

  // Show access already inherited by legacy grants before the administrator edits it.
  if (studentPopulationScopes.some(scope => selection.has(scope))) selection.add('Academic');
  if (selection.has('Academic') || selection.has('DepartmentHead') || selection.has('DepartmentDeputy')) {
    selection.add('Behaviour');
  }
  if (selection.has('Health')) selection.add('MentalHealth');
  selection.add('DataTypes');
  return selection;
}

export function teacherScopesForSave(selected: ReadonlySet<string>, saved: string[]): string[] {
  if (selected.has('All')) return ['All'];
  const scopes = [...selected];
  if (!selected.has('DataTypes') || saved.includes('DataTypes') || saved.includes('All')) return scopes;

  // Keep legacy grants as long as they still represent the administrator's selection.
  const originalSelection = editableTeacherScopes(saved, true);
  const legacyScopes = scopes.filter(scope =>
    scope !== 'DataTypes' && (saved.includes(scope) || !originalSelection.has(scope)));
  const legacySelection = editableTeacherScopes(legacyScopes, true);
  return legacySelection.size === selected.size && scopes.every(scope => legacySelection.has(scope))
    ? legacyScopes : scopes;
}

export function toggleTeacherScope(current: Iterable<string>, scope: string, separate: boolean): Set<string> {
  const existing = new Set(current);
  if (scope === 'All') return existing.has('All') ? new Set(separate ? ['DataTypes'] : []) : new Set(['All']);

  existing.delete('All');
  const next = editableTeacherScopes(existing, separate);
  if (existing.has(scope)) {
    next.delete(scope);
    return next;
  }
  if (separate && studentPopulationScopes.includes(scope)) {
    for (const item of studentPopulationScopes) next.delete(item);
    if (scope !== 'SchoolLevel') next.delete('DepartmentDeputy');
  }
  if (scope === 'DepartmentHead') next.delete('DepartmentDeputy');
  if (scope === 'DepartmentDeputy') {
    next.delete('DepartmentHead');
    if (separate) {
      next.delete('Class');
      next.delete('Grade');
    }
  }
  next.add(scope);
  return next;
}
