import { editableTeacherScopes, studentPopulationScopes, teacherScopesForSave, toggleTeacherScope } from './teacher-scope-selection';
import { Component, OnInit, computed, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LanguageService } from '../core/language/language.service';
import { SubjectOrganization, TeacherAccessUser, UserAccessService } from './user-access.service';
import { SubjectAccessPickerComponent } from './subject-access-picker.component';
import { SubjectOrganizationComponent } from './subject-organization.component';
import { emptySubjectOrganization } from './subject-organization';

@Component({
  selector: 'app-user-access-management',
  imports: [FormsModule, SubjectAccessPickerComponent, SubjectOrganizationComponent],
  template: `
    <section class="space-y-6">
      <div class="flex flex-wrap items-start justify-between gap-4">
        <div>
        <p class="text-sm uppercase tracking-[0.18em] text-[#8a6811]">{{ language.t('access.eyebrow') }}</p>
        <h2 class="mt-2 text-3xl font-semibold text-[#32124f]">{{ language.t('access.title') }}</h2>
        <p class="mt-2 max-w-3xl text-[#6f6877]">{{ language.t('access.description') }}</p>
        </div>
        @if (organizationSupported() && !organizing()) {
          <button type="button" class="rounded-lg border border-[#cfc3df] bg-white px-4 py-3 text-sm font-semibold text-[#4b2070] hover:bg-[#f5f1f8] disabled:opacity-40" [disabled]="saving()" (click)="organizing.set(true)">{{ language.t('access.organizeSubjects') }}</button>
        }
      </div>

      @if (error()) {
        <p role="alert" class="rounded-md bg-red-50 px-4 py-3 text-sm text-red-700">{{ error() }}</p>
      }
      @if (success()) {
        <p role="status" class="rounded-md border border-[#d8ead0] bg-[#f5fff0] px-4 py-3 text-sm text-[#3f6f24]">{{ success() }}</p>
      }

      @if (loading()) {
        <p role="status" class="rounded-xl border border-[#ded7e4] bg-white p-8 text-center text-sm text-[#746a7c]">{{ language.t('access.loading') }}</p>
      } @else if (organizing()) {
        <app-subject-organization [subjects]="subjects()" [organization]="subjectOrganization()" (saved)="subjectOrganization.set($event)" (close)="organizing.set(false)" />
      } @else {
      <div class="grid min-h-[610px] overflow-hidden rounded-xl border border-[#ded7e4] bg-white shadow-[0_12px_35px_rgba(50,18,79,0.08)] lg:grid-cols-[300px_1fr]">
        <aside class="border-b border-[#e7e1eb] bg-[#fbfafc] p-4 lg:border-b-0 lg:border-r">
          <label class="block">
            <span class="text-xs font-bold uppercase tracking-[0.14em] text-[#817389]">{{ language.t('access.teachers') }}</span>
            <input class="mt-3 w-full rounded-md border border-[#d8d0df] px-3 py-2.5 text-sm outline-none focus:border-[#4b2070]"
              [ngModel]="search()" (ngModelChange)="setSearch($event)" [placeholder]="language.t('access.search')" />
          </label>
          <div class="mt-3 space-y-1">
            @for (user of pagedUsers(); track user.userId) {
              <button type="button" class="w-full min-w-0 rounded-md border px-3 py-1.5 text-left transition"
                [class.border-[#5b35f2]]="selectedUser()?.userId === user.userId"
                [class.bg-[#5337ed]]="selectedUser()?.userId === user.userId"
                [class.text-white]="selectedUser()?.userId === user.userId"
                [class.border-[#e0dae5]]="selectedUser()?.userId !== user.userId"
                [class.hover:bg-[#f5f1f8]]="selectedUser()?.userId !== user.userId"
                [disabled]="saving()"
                (click)="requestSelectUser(user)">
                <span class="block truncate text-sm font-semibold leading-5" [title]="user.fullName">{{ user.fullName }}</span>
                <span class="block truncate text-xs leading-4 opacity-75" [title]="user.email || user.username">{{ user.email || user.username }}</span>
              </button>
            } @empty {
              <p class="px-2 py-5 text-sm text-[#756a7d]">{{ language.t('access.noTeachers') }}</p>
            }
          </div>
          @if (filteredUsers().length) {
            <nav class="mt-4 border-t border-[#e7e1eb] pt-4" [attr.aria-label]="language.t('access.teachers')">
              <p class="text-xs text-[#756a7d]" role="status">{{ paginationLabel() }}</p>
              <div class="mt-3 flex gap-2">
                <button type="button" class="min-w-0 flex-1 rounded-md border border-[#d8d0df] bg-white px-2 py-2 text-xs font-semibold text-[#32124f] hover:bg-[#f5f1f8] disabled:cursor-not-allowed disabled:opacity-40"
                  [disabled]="page() <= 1" (click)="goToPage(page() - 1)">{{ language.t('pagination.previous') }}</button>
                <button type="button" class="min-w-0 flex-1 rounded-md border border-[#d8d0df] bg-white px-2 py-2 text-xs font-semibold text-[#32124f] hover:bg-[#f5f1f8] disabled:cursor-not-allowed disabled:opacity-40"
                  [disabled]="page() >= totalPages()" (click)="goToPage(page() + 1)">{{ language.t('pagination.next') }}</button>
              </div>
            </nav>
          }
        </aside>

        <main class="min-w-0 p-5 sm:p-7">
          <fieldset class="min-w-0" [disabled]="saving()">
          @if (selectedUser(); as user) {
            <div class="flex flex-wrap items-start justify-between gap-4">
              <div>
                <h3 class="text-xl font-semibold text-[#23172e]">{{ language.t('access.assigned') }}</h3>
                <p class="mt-1 text-sm text-[#716779]">{{ user.fullName }} · {{ selectedCount() }} {{ language.t('access.selected') }}</p>
              </div>
              <div class="flex flex-wrap items-center gap-3">
                @if (hasChanges()) {
                  <span class="text-xs font-semibold text-[#8a6811]">{{ language.t('access.unsavedAccess') }}</span>
                  <button type="button" class="text-xs font-semibold text-[#746a7c] hover:underline" (click)="selectUser(user)">{{ language.t('access.discardOrganization') }}</button>
                }
                <button type="button" class="rounded-lg bg-[#5739ed] px-5 py-3 text-sm font-semibold text-white hover:bg-[#462bd2] disabled:opacity-60"
                  [disabled]="saving() || !hasChanges()" (click)="save()">
                  {{ saving() ? language.t('access.saving') : language.t('access.save') }}
                </button>
              </div>
            </div>

            <fieldset class="mt-6">
              <legend class="font-semibold text-[#32124f]">{{ language.t('access.dataTypes') }}</legend>
              <div class="mt-2 grid grid-cols-[repeat(auto-fit,minmax(min(100%,13rem),1fr))] gap-2">
                @for (scope of dataScopes(); track scope) {
                  <button type="button"
                    class="flex min-h-11 items-start justify-between gap-2 rounded-lg border px-3 py-2 text-left transition focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#5b35f2]"
                    [class.border-[#5b35f2]]="hasScope(scope)" [class.bg-[#f0f1ff]]="hasScope(scope)"
                    [class.ring-1]="hasScope(scope)" [class.ring-[#5b35f2]/15]="hasScope(scope)"
                    [class.border-[#ddd7e3]]="!hasScope(scope)"
                    [attr.aria-pressed]="hasScope(scope)" (click)="toggleScope(scope)">
                    <span class="min-w-0">
                      <strong class="block text-sm leading-5 text-[#23172e]">{{ language.t('access.scope.' + scope + '.title') }}</strong>
                      <span class="mt-0.5 block text-xs leading-4 text-[#6f6877]">{{ language.t('access.scope.' + scope + '.description') }}</span>
                    </span>
                    <span aria-hidden="true" class="mt-0.5 grid size-4 shrink-0 place-items-center rounded border text-xs font-bold leading-none"
                      [class.border-[#5b35f2]]="hasScope(scope)" [class.bg-[#5b35f2]]="hasScope(scope)"
                      [class.text-white]="hasScope(scope)">{{ hasScope(scope) ? '✓' : '' }}</span>
                  </button>
                }
              </div>
            </fieldset>

            @if (!hasScope('All') && !hasScope('DepartmentDeputy')) {
              <fieldset class="mt-6">
                <legend class="font-semibold text-[#32124f]">{{ language.t('access.studentPopulation') }}</legend>
                <div class="mt-2 flex flex-wrap gap-2">
                  @for (scope of populationScopes; track scope) {
                    <button type="button" class="rounded-md border border-[#ded7e4] px-4 py-2 text-sm"
                      [class.bg-[#f0f1ff]]="hasScope(scope)" [attr.aria-pressed]="hasScope(scope)" (click)="toggleScope(scope)">
                      {{ language.t('access.scope.' + scope + '.title') }}
                    </button>
                  }
                </div>
                <p class="mt-2 text-xs text-[#746a7c]">{{ language.t('access.studentPopulationHint') }}</p>
              </fieldset>
            }

            @if (hasScope('Class') && !hasScope('All')) {
              <section class="mt-6 rounded-xl border border-[#ded7e4] bg-[#faf9fc] p-5">
                <h4 class="font-semibold text-[#32124f]">{{ language.t('access.classes') }}</h4>
                <p class="mt-1 text-sm text-[#746a7c]">{{ language.t('access.classesHint') }}</p>
                <div class="mt-4 grid max-h-64 gap-2 overflow-y-auto sm:grid-cols-2 lg:grid-cols-3">
                  @for (homeroom of homerooms(); track homeroom) {
                    <label class="flex cursor-pointer items-center gap-3 rounded-md border border-[#e0dae5] bg-white px-3 py-2.5 text-sm">
                      <input type="checkbox" class="h-4 w-4 accent-[#4b2070]" [checked]="selectedHomerooms().has(homeroom)"
                        (change)="toggleHomeroom(homeroom)" />
                      <span>{{ homeroom }}</span>
                    </label>
                  }
                </div>
              </section>
            }
            @if (hasScope('Grade') && !hasScope('All')) {
              <section class="mt-6 rounded-xl border border-[#ded7e4] bg-[#faf9fc] p-5">
                <h4 class="font-semibold text-[#32124f]">{{ language.t('access.gradeLevels') }}</h4>
                <p class="mt-1 text-sm text-[#746a7c]">{{ language.t('access.gradeLevelsHint') }}</p>
                <div class="mt-4 grid gap-2 sm:grid-cols-3 lg:grid-cols-4">
                  @for (grade of gradeLevels(); track grade) {
                    <label class="flex cursor-pointer items-center gap-3 rounded-md border border-[#e0dae5] bg-white px-3 py-2.5 text-sm">
                      <input type="checkbox" class="h-4 w-4 accent-[#4b2070]" [checked]="selectedGradeLevels().has(grade)"
                        (change)="toggleGradeLevel(grade)" />
                      <span>{{ language.t('access.gradeLabel') }} {{ grade }}</span>
                    </label>
                  }
                </div>
              </section>
            }
            @if ((hasScope('DepartmentHead') || hasScope('DepartmentDeputy')) && !hasScope('All')) {
              <app-subject-access-picker [subjects]="subjects()" [organization]="subjectOrganization()" [selected]="selectedSubjects()" [disabled]="saving()" [canOrganize]="organizationSupported()"
                (selectedChange)="selectedSubjects.set($event); success.set(null)" (organize)="organizing.set(true)" />
            }
            @if ((hasScope('SchoolLevel') || hasScope('DepartmentDeputy')) && !hasScope('All')) {
              <section class="mt-6 rounded-xl border border-[#ded7e4] bg-[#faf9fc] p-5">
                <h4 class="font-semibold text-[#32124f]">{{ language.t('access.schoolLevels') }}</h4>
                <p class="mt-1 text-sm text-[#746a7c]">{{ language.t('access.schoolLevelsHint') }}</p>
                <div class="mt-4 grid gap-2 sm:grid-cols-2 lg:grid-cols-3">
                  @for (schoolLevel of schoolLevels(); track schoolLevel) {
                    <label class="flex cursor-pointer items-center gap-3 rounded-md border border-[#e0dae5] bg-white px-3 py-2.5 text-sm">
                      <input type="checkbox" class="h-4 w-4 accent-[#4b2070]" [checked]="selectedSchoolLevels().has(schoolLevel)"
                        (change)="toggleSchoolLevel(schoolLevel)" />
                      <span>{{ language.t('access.schoolLevel.' + schoolLevel + '.title') }}</span>
                    </label>
                  }
                </div>
              </section>
            }
          } @else {
            <div class="grid min-h-[420px] place-items-center text-center text-[#746a7c]">
              <div><p class="text-lg font-semibold text-[#32124f]">{{ language.t('access.chooseTeacher') }}</p></div>
            </div>
          }
          </fieldset>
        </main>
      </div>
      }
    </section>
  `,
})
export class UserAccessManagementComponent implements OnInit {
  readonly users = signal<TeacherAccessUser[]>([]);
  readonly scopes = signal<string[]>([]);
  readonly populationScopes = studentPopulationScopes;
  readonly dataScopes = computed(() => this.scopes().filter(scope =>
    scope !== 'DataTypes' && !this.populationScopes.includes(scope)));
  readonly homerooms = signal<string[]>([]);
  readonly schoolLevels = signal<string[]>([]);
  readonly gradeLevels = signal<string[]>([]);
  readonly selectedUser = signal<TeacherAccessUser | null>(null);
  readonly selectedScopes = signal(new Set<string>());
  readonly selectedHomerooms = signal(new Set<string>());
  readonly selectedSchoolLevels = signal(new Set<string>());
  readonly selectedGradeLevels = signal(new Set<string>());
  readonly subjects = signal<{key: string; name: string}[]>([]);
  readonly subjectOrganization = signal<SubjectOrganization>(emptySubjectOrganization());
  readonly organizationSupported = signal(false);
  readonly organizing = signal(false);
  readonly loading = signal(true);
  readonly selectedSubjects = signal(new Set<string>());
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  readonly success = signal<string | null>(null);
  readonly search = signal('');
  readonly pageSize = 10;
  private readonly requestedPage = signal(1);

  readonly filteredUsers = computed(() => {
    const term = this.search().trim().toLocaleLowerCase();
    return term ? this.users().filter((user) =>
      `${user.fullName} ${user.username} ${user.email || ''}`.toLocaleLowerCase().includes(term)) : this.users();
  });
  readonly totalPages = computed(() => Math.max(1, Math.ceil(this.filteredUsers().length / this.pageSize)));
  readonly page = computed(() => Math.min(this.requestedPage(), this.totalPages()));
  readonly pagedUsers = computed(() => {
    const start = (this.page() - 1) * this.pageSize;
    return this.filteredUsers().slice(start, start + this.pageSize);
  });
  readonly selectedCount = computed(() => this.selectedScopes().has('All')
    ? this.scopes().filter(scope => scope !== 'DataTypes').length
    : [...this.selectedScopes()].filter(scope => scope !== 'DataTypes').length);
  private readonly savedScopeSelection = computed(() =>
    editableTeacherScopes(this.selectedUser()?.scopes ?? [], this.scopes().includes('DataTypes')));
  readonly hasChanges = computed(() => {
    const user = this.selectedUser();
    if (!user) return false;
    const matches = (selected: Set<string>, saved: string[] = []) => selected.size === saved.length && saved.every(value => selected.has(value));
    return !matches(this.selectedScopes(), [...this.savedScopeSelection()]) || !matches(this.selectedHomerooms(), user.homerooms)
      || !matches(this.selectedSchoolLevels(), user.schoolLevels) || !matches(this.selectedGradeLevels(), user.gradeLevels)
      || !matches(this.selectedSubjects(), user.subjectKeys);
  });

  constructor(private readonly accessService: UserAccessService, readonly language: LanguageService) {}

  setSearch(value: string): void {
    this.search.set(value);
    this.requestedPage.set(1);
  }

  goToPage(page: number): void {
    this.requestedPage.set(Math.max(1, Math.min(page, this.totalPages())));
  }

  paginationLabel(): string {
    return this.language.t('accounts.paginationSummary')
      .replace('{page}', String(this.page()))
      .replace('{pages}', String(this.totalPages()))
      .replace('{total}', String(this.filteredUsers().length));
  }

  ngOnInit(): void {
    this.accessService.load().subscribe({
      next: (data) => {
        this.users.set(data.users);
        this.scopes.set(data.availableScopes);
        this.homerooms.set(data.availableHomerooms);
        this.schoolLevels.set(data.availableSchoolLevels);
        this.gradeLevels.set(data.availableGradeLevels ?? []);
        this.subjects.set(data.availableSubjects ?? []);
        this.subjectOrganization.set(data.subjectOrganization ?? emptySubjectOrganization());
        this.organizationSupported.set(!!data.subjectOrganization);
        this.loading.set(false);
        if (data.users.length) this.selectUser(data.users[0]);
      },
      error: () => { this.error.set(this.language.t('access.loadError')); this.loading.set(false); },
    });
  }

  selectUser(user: TeacherAccessUser): void {
    this.selectedUser.set(user);
    this.selectedScopes.set(this.savedScopeSelection());
    this.selectedHomerooms.set(new Set(user.homerooms));
    this.selectedSchoolLevels.set(new Set(user.schoolLevels));
    this.selectedGradeLevels.set(new Set(user.gradeLevels ?? []));
    this.selectedSubjects.set(new Set(user.subjectKeys ?? []));
    this.error.set(null);
    this.success.set(null);
  }

  requestSelectUser(user: TeacherAccessUser): void {
    if (this.saving() || user.userId === this.selectedUser()?.userId) return;
    if (this.hasChanges() && !window.confirm(this.language.t('access.confirmSwitchUser'))) return;
    this.selectUser(user);
  }

  hasScope(scope: string): boolean { return this.selectedScopes().has(scope); }

  toggleScope(scope: string): void {
    this.selectedScopes.set(toggleTeacherScope(this.selectedScopes(), scope, this.scopes().includes('DataTypes')));
  }

  toggleHomeroom(homeroom: string): void {
    const next = new Set(this.selectedHomerooms());
    next.has(homeroom) ? next.delete(homeroom) : next.add(homeroom);
    this.selectedHomerooms.set(next);
  }

  toggleSchoolLevel(schoolLevel: string): void {
    const next = new Set(this.selectedSchoolLevels());
    next.has(schoolLevel) ? next.delete(schoolLevel) : next.add(schoolLevel);
    this.selectedSchoolLevels.set(next);
  }

  toggleGradeLevel(grade: string): void {
    const next = new Set(this.selectedGradeLevels());
    next.has(grade) ? next.delete(grade) : next.add(grade);
    this.selectedGradeLevels.set(next);
  }

  toggleSubject(key: string): void {
    const next = new Set(this.selectedSubjects());
    next.has(key) ? next.delete(key) : next.add(key);
    this.selectedSubjects.set(next);
  }

  save(): void {
    if (this.saving()) return;
    const user = this.selectedUser();
    if (!user || this.selectedScopes().size === 0 ||
      this.hasScope('DataTypes') && !this.dataScopes().some(scope => this.hasScope(scope))) {
      this.error.set(this.language.t('access.selectOne'));
      return;
    }
    if (this.hasScope('Class') && !this.hasScope('All') && this.selectedHomerooms().size === 0) {
      this.error.set(this.language.t('access.selectClass'));
      return;
    }
    if ((this.hasScope('SchoolLevel') || this.hasScope('DepartmentDeputy')) && !this.hasScope('All') && this.selectedSchoolLevels().size === 0) {
      this.error.set(this.language.t('access.selectSchoolLevel'));
      return;
    }
    if ((this.hasScope('DepartmentHead') || this.hasScope('DepartmentDeputy')) && !this.hasScope('All') && this.selectedSubjects().size === 0) {
      this.error.set(this.language.t('access.selectSubjects'));
      return;
    }
    if (this.hasScope('Grade') && !this.hasScope('All') && this.selectedGradeLevels().size === 0) {
      this.error.set(this.language.t('access.selectGrade'));
      return;
    }
    const scopes = teacherScopesForSave(this.selectedScopes(), user.scopes);
    const homerooms = scopes.includes('Class') ? [...this.selectedHomerooms()] : [];
    const schoolLevels = scopes.includes('SchoolLevel') || scopes.includes('DepartmentDeputy') ? [...this.selectedSchoolLevels()] : [];
    const gradeLevels = scopes.includes('Grade') ? [...this.selectedGradeLevels()] : [];
    this.saving.set(true);
    this.error.set(null);
    this.accessService.update(user.userId, scopes, homerooms, schoolLevels, gradeLevels, [...this.selectedSubjects()]).subscribe({
      next: (updated) => {
        this.users.update((users) => users.map((item) => item.userId === updated.userId ? updated : item));
        this.selectUser(updated);
        this.success.set(this.language.t('access.saved'));
        this.saving.set(false);
      },
      error: (response) => {
        this.error.set(response?.error?.message || this.language.t('access.saveError'));
        this.saving.set(false);
      },
    });
  }
}
