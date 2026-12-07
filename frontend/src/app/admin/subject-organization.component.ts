import { Component, EventEmitter, Input, OnChanges, Output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LanguageService } from '../core/language/language.service';
import { SubjectAccessOption, SubjectOrganization, UserAccessService } from './user-access.service';
import { emptySubjectOrganization, moveSubjects, normalizeSubjectSearch, reconcileSubjectOrganization, reorderSubject, subjectSections } from './subject-organization';

@Component({
  selector: 'app-subject-organization',
  imports: [FormsModule],
  templateUrl: './subject-organization.component.html',
  styles: ':host { display: block; min-width: 0; }',
})
export class SubjectOrganizationComponent implements OnChanges {
  @Input() subjects: SubjectAccessOption[] = [];
  @Input() organization: SubjectOrganization = emptySubjectOrganization();
  @Output() saved = new EventEmitter<SubjectOrganization>();
  @Output() close = new EventEmitter<void>();
  draft = emptySubjectOrganization();
  selected = new Set<string>();
  groupName = '';
  targetGroup = '';
  search = '';
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  readonly success = signal(false);

  constructor(private readonly service: UserAccessService, readonly language: LanguageService) {}

  ngOnChanges(): void {
    if (JSON.stringify(this.draft) !== JSON.stringify(reconcileSubjectOrganization(this.organization, this.subjects))) this.reset();
  }
  get dirty(): boolean { return JSON.stringify(this.draft) !== JSON.stringify(reconcileSubjectOrganization(this.organization, this.subjects)); }
  get sections() {
    const options = new Map(this.subjects.map(subject => [subject.key, subject]));
    const term = normalizeSubjectSearch(this.search);
    return subjectSections(this.draft, this.subjects).map(group => ({ ...group,
      subjects: group.subjectKeys.map((key, index) => ({ ...options.get(key)!, position: index + 1 }))
        .filter(subject => !term || normalizeSubjectSearch(`${subject.name} ${subject.key}`).includes(term)),
    }));
  }
  get visibleKeys(): string[] { return this.sections.flatMap(group => group.subjects.map(subject => subject.key)); }

  reset(): void {
    this.draft = reconcileSubjectOrganization(this.organization, this.subjects);
    this.selected = new Set();
    this.error.set(null);
    this.success.set(false);
  }

  toggle(key: string): void {
    const next = new Set(this.selected);
    next.has(key) ? next.delete(key) : next.add(key);
    this.selected = next;
  }

  selectShown(): void { this.selected = new Set([...this.selected, ...this.visibleKeys]); }
  clearSelection(): void { this.selected = new Set(); }

  addGroup(): void {
    const name = this.groupName.trim();
    if (!name || name.length > 100 || this.draft.groups.some(group => normalizeSubjectSearch(group.name) === normalizeSubjectSearch(name))) {
      this.error.set(this.language.t('access.groupNameError')); return;
    }
    if (this.draft.groups.length >= 100) return;
    const id = crypto.randomUUID();
    this.draft = { ...this.draft, groups: [...this.draft.groups, { id, name, subjectKeys: [] }] };
    this.targetGroup = id;
    this.groupName = '';
    this.changed();
  }

  renameGroup(id: string, name: string): void {
    this.draft = { ...this.draft, groups: this.draft.groups.map(group => group.id === id ? { ...group, name } : group) };
    this.changed();
  }

  removeGroup(id: string): void {
    const group = this.draft.groups.find(group => group.id === id);
    if (!group) return;
    this.draft = moveSubjects(this.draft, new Set(group.subjectKeys), '');
    this.draft = { ...this.draft, groups: this.draft.groups.filter(item => item.id !== id) };
    if (this.targetGroup === id) this.targetGroup = '';
    this.changed();
  }

  moveGroup(id: string, delta: number): void {
    const groups = [...this.draft.groups];
    const index = groups.findIndex(group => group.id === id);
    if (index < 0 || index + delta < 0 || index + delta >= groups.length) return;
    [groups[index], groups[index + delta]] = [groups[index + delta], groups[index]];
    this.draft = { ...this.draft, groups };
    this.changed();
  }

  moveSelected(): void {
    this.draft = moveSubjects(this.draft, this.selected, this.targetGroup);
    this.selected = new Set();
    this.changed();
  }

  reorder(groupId: string, key: string, position: number): void {
    this.draft = reorderSubject(this.draft, groupId, key, position);
    this.changed();
  }

  setPosition(groupId: string, key: string, event: Event): void {
    const input = event.target as HTMLInputElement;
    if (input.value.trim()) this.reorder(groupId, key, Number(input.value));
    const keys = groupId ? this.draft.groups.find(group => group.id === groupId)!.subjectKeys : this.draft.ungroupedSubjectKeys;
    input.value = String(keys.indexOf(key) + 1);
  }

  private changed(): void { this.success.set(false); this.error.set(null); }

  save(): void {
    if (this.saving() || !this.dirty) return;
    const names = this.draft.groups.map(group => normalizeSubjectSearch(group.name));
    if (names.some(name => !name) || new Set(names).size !== names.length || this.draft.groups.some(group => group.name.trim().length > 100)) {
      this.error.set(this.language.t('access.groupNameError')); return;
    }
    this.saving.set(true);
    this.error.set(null);
    this.service.saveSubjectOrganization(this.draft).subscribe({
      next: organization => {
        this.organization = organization;
        this.reset();
        this.saving.set(false);
        this.success.set(true);
        this.saved.emit(organization);
      },
      error: response => {
        this.saving.set(false);
        this.error.set(this.language.t(response?.status === 409 ? 'access.organizationConflict' : 'access.organizationSaveError'));
      },
    });
  }
}
