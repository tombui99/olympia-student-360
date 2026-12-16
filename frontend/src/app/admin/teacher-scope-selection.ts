export const studentPopulationScopes = ['SchoolLevel', 'Grade', 'Class'];

export function toggleTeacherScope(current: Iterable<string>, scope: string, separate: boolean): Set<string> {
  const existing = new Set(current);
  const next = new Set(existing);
  if (scope === 'All') return next.has('All') ? new Set(separate ? ['DataTypes'] : []) : new Set(['All']);

  next.delete('All');
  if (separate && !next.has('DataTypes')) {
    if (studentPopulationScopes.some(item => next.has(item))) next.add('Academic');
    if (next.has('Academic') || next.has('DepartmentHead') || next.has('DepartmentDeputy')) next.add('Behaviour');
    if (next.has('Health')) next.add('MentalHealth');
    next.add('DataTypes');
  }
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
