import { Component, EventEmitter, Input, Output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LanguageService } from '../core/language/language.service';
import { SubjectAccessOption, SubjectOrganization } from './user-access.service';
import { emptySubjectOrganization, normalizeSubjectSearch, subjectSections } from './subject-organization';

@Component({
  selector: 'app-subject-access-picker',
  imports: [FormsModule],
  templateUrl: './subject-access-picker.component.html',
  styles: ':host { display: block; min-width: 0; }',
})
export class SubjectAccessPickerComponent {
  @Input() subjects: SubjectAccessOption[] = [];
  @Input() organization: SubjectOrganization = emptySubjectOrganization();
  @Input() selected = new Set<string>();
  @Input() disabled = false;
  @Output() selectedChange = new EventEmitter<Set<string>>();
  @Output() organize = new EventEmitter<void>();
  @Input() canOrganize = false;
  search = '';
  groupId = '*';
  selectedOnly = false;

  constructor(readonly language: LanguageService) {}

  get sections() {
    const options = new Map(this.subjects.map(subject => [subject.key, subject]));
    const term = normalizeSubjectSearch(this.search);
    return subjectSections(this.organization, this.subjects)
      .filter(group => this.groupId === '*' || group.id === this.groupId)
      .map(group => ({
        ...group,
        selectedCount: group.subjectKeys.filter(key => this.selected.has(key)).length,
        subjects: group.subjectKeys.map(key => options.get(key)!).filter(subject =>
          (!this.selectedOnly || this.selected.has(subject.key)) &&
          (!term || normalizeSubjectSearch(`${subject.name} ${subject.key}`).includes(term))),
      })).filter(group => group.subjects.length > 0);
  }

  get visibleKeys(): string[] { return this.sections.flatMap(group => group.subjects.map(subject => subject.key)); }
  get selectedSubjects(): SubjectAccessOption[] { return this.subjects.filter(subject => this.selected.has(subject.key)); }
  countSelected(subjects: SubjectAccessOption[]): number { return subjects.filter(subject => this.selected.has(subject.key)).length; }

  selectKeys(keys: string[], checked: boolean): void {
    if (this.disabled) return;
    const next = new Set(this.selected);
    for (const key of keys) checked ? next.add(key) : next.delete(key);
    this.selectedChange.emit(next);
  }

  toggleSubject(key: string): void { this.selectKeys([key], !this.selected.has(key)); }

  toggleSection(subjects: SubjectAccessOption[]): void {
    this.selectKeys(subjects.map(subject => subject.key), this.countSelected(subjects) !== subjects.length);
  }
}
