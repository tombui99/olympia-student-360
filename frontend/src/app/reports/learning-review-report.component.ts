import { reportEvidence, StandardAiEvidence, summaryEvidence } from './ai-report-evidence';
import { isAssessmentCategory, assessmentCategoryChoices } from './assessment-categories';
import { Component, computed, inject, Input, OnChanges, OnDestroy, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute, ParamMap, Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { LanguageService } from '../core/language/language.service';
import { ToastService } from '../core/toast/toast.service';
import {
  LearningAssignmentOption, LearningReportKey, LearningReportOptions,
  LearningReportQuery, LearningReportResult, LearningReportsService, HomeworkSummaryClass,
} from './learning-reports.service';
import { SearchableMultiSelectComponent } from './searchable-multi-select.component';
import { ReportExcelExportService, ReportExportLimitError } from './report-excel-export.service';
import { ReportExportButtonComponent } from './report-export-button.component';
import { ActivityPeriodFilterComponent } from './activity-period-filter.component';
import { activityWeeks, ActivityPeriodSelection, normalizeActivityPeriod } from './activity-period';

@Component({
  selector: 'app-learning-review-report',
  imports: [FormsModule, SearchableMultiSelectComponent, ReportExportButtonComponent, ActivityPeriodFilterComponent],
  template: `
    <section class="relative overflow-visible rounded-xl border border-[#e7e0eb] bg-white shadow-[0_12px_35px_rgba(50,18,79,0.07)]" [attr.aria-busy]="loading()">
      @if (loading() && result()) {
        <div class="no-print absolute inset-0 z-30 flex justify-center rounded-xl bg-white/70 pt-36" role="status">
          <div class="flex h-fit items-center gap-3 rounded-full bg-white px-5 py-3 text-sm font-semibold text-[#5f5368] shadow-md">
            <span class="h-6 w-6 animate-spin rounded-full border-2 border-[#e6dfea] border-t-[#6d3a91]"></span>
            {{ t('reports.loading') }}
          </div>
        </div>
      }
      <div class="flex flex-wrap items-start justify-between gap-3 border-b border-[#eee8f1] px-5 py-5 sm:px-6">
        <div>
          <p class="text-xs font-bold uppercase tracking-[0.14em] text-[#8a6811]">{{ periodLabel }}</p>
          <h3 class="mt-1 text-xl font-semibold text-[#32124f]">{{ t('reports.learningReview.' + reportKey + '.title') }}</h3>
          <p class="mt-1 text-sm leading-6 text-[#6f6877]">{{ t('reports.learningReview.' + reportKey + '.description') }}</p>
          @if (appliedQuery; as applied) {
            <p class="mt-2 text-xs text-[#817589]">{{ activityPeriodLabel(applied) }}</p>
          }
        </div>
        <app-report-export-button [exporting]="exporting()" [disabled]="!result()?.aggregateAvailable || !result()?.totalCount" (exportRequested)="exportExcel()" />
      </div>
      <form class="no-print grid min-w-0 gap-4 border-b border-[#eee8f1] bg-[#fdfbfe] p-5 sm:grid-cols-2 xl:grid-cols-3 [&>*]:min-w-0" (ngSubmit)="run()">
        <app-searchable-multi-select
          [label]="t('reports.leadership.subaccounts')"
          [searchPlaceholder]="t('reports.leadership.searchSubaccounts')"
          [emptySelectionLabel]="t('reports.leadership.allSubaccounts')"
          [hint]="t('reports.leadership.allSubaccounts')"
          [options]="subaccountChoices()" [selected]="selectedSubaccountOptionIds()"
          (selectedChange)="selectSubaccounts($event)" />
        <app-searchable-multi-select
          [label]="t('reports.learningReview.courses')"
          [searchPlaceholder]="t('reports.learningReview.searchCourses')"
          [emptySelectionLabel]="t(reportKey === 'reading-completion' ? 'reports.learningReview.chooseCourseFirst' : 'reports.learningReview.allCoursesShort')"
          [hint]="t(reportKey === 'reading-completion' ? 'reports.learningReview.chooseCourseFirst' : 'reports.learningReview.allCourses')"
          [options]="courseChoices()" [selected]="query.courseIds"
          (selectedChange)="selectCourses($event)" />
        <label class="grid min-w-0 content-start gap-1 self-start text-sm font-semibold text-[#32124f]">
          {{ t('reports.leadership.assessmentCategory') }}
          <select class="h-11 w-full min-w-0 max-w-full rounded-md border border-[#d8d0df] bg-white px-3 font-normal" name="assessmentCategory" [ngModel]="query.assessmentCategory" (ngModelChange)="selectCategory($event)">
            @for (category of categoryChoices(); track category) {
              <option [value]="category">{{ t('reports.leadership.category.' + category) }}</option>
            }
          </select>
        </label>
        <app-searchable-multi-select
          [label]="t('reports.learningReview.assignmentGroups')"
          [searchPlaceholder]="t('reports.learningReview.searchGroups')"
          [emptySelectionLabel]="t('reports.learningReview.allGroupsShort')"
          [hint]="t('reports.learningReview.exactGroupHint')"
          [options]="groupChoices()" [selected]="query.assignmentGroupNames"
          (selectedChange)="selectGroups($event)" />
        @if (usesAssignmentPicker()) {
          <label class="grid content-start gap-1 self-start text-sm font-semibold text-[#32124f]">
            {{ t('reports.learningReview.searchAssignments') }}
            <input class="h-11 rounded-md border border-[#d8d0df] bg-white px-3 font-normal" name="assignmentSearch"
              [disabled]="!query.courseIds.length" [ngModel]="assignmentSearch" (ngModelChange)="searchAssignments($event)" maxlength="80" />
          </label>
          <app-searchable-multi-select
            [label]="t('reports.learningReview.assignments')"
            [searchPlaceholder]="t('reports.learningReview.searchAssignments')"
            [emptySelectionLabel]="t('reports.learningReview.noAssignmentsSelected')"
            [hint]="t(query.courseIds.length ? 'reports.learningReview.chooseAssignments' : 'reports.learningReview.chooseCourseFirst')"
            [loading]="assignmentsLoading()"
            [options]="assignmentChoices()" [selected]="query.assignmentIds"
            (selectedChange)="selectAssignments($event)" />
        }
        @if (!activityPeriod) {
        <app-activity-period-filter class="sm:col-span-2 xl:col-span-3" [academicYear]="academicYear"
          [month]="query.month" [weekStart]="query.weekStart"
          (periodChange)="query.month = $event.month; query.weekStart = $event.weekStart" />
        }
        @if (reportKey === 'missing-frequency') {
          <label class="grid content-start gap-1 self-start text-sm font-semibold text-[#32124f]">
            {{ t('reports.learningReview.maxMissing') }}
            <input class="h-11 rounded-md border border-[#d8d0df] bg-white px-3 font-normal" type="number" min="0" max="1000" name="maxMissing" [(ngModel)]="query.maxMissing" />
          </label>
        }
        @if (reportKey === 'homework-achievement') {
          <p class="text-sm leading-6 text-[#65596d] sm:col-span-2 xl:col-span-3">{{ t('reports.learningReview.coefficientHelp') }}</p>
          <label class="grid content-start gap-1 self-start text-sm font-semibold text-[#32124f]">
            {{ t('reports.learningReview.minScore') }}
            <input class="h-11 rounded-md border border-[#d8d0df] bg-white px-3 font-normal" type="number" min="0" max="100" name="minScore" [(ngModel)]="query.minScore" />
          </label>
        }
        @if (reportKey === 'reading-completion' || reportKey === 'grading-coverage') {
          <label class="grid content-start gap-1 self-start text-sm font-semibold text-[#32124f]">
            {{ t('reports.learningReview.minRate') }}
            <input class="h-11 rounded-md border border-[#d8d0df] bg-white px-3 font-normal" type="number" min="0" max="100" name="minCompletion" [(ngModel)]="query.minCompletion" />
          </label>
        }
        @if (reportKey === 'class-assessment') {
          <label class="grid gap-1 self-start text-sm font-semibold text-[#32124f]">
            {{ t('reports.learningReview.greenMinimum') }}
            <input class="h-11 rounded-md border px-3" type="number" min="0" max="100" name="greenMinimum" [(ngModel)]="query.minScore" />
          </label>
          <label class="grid gap-1 self-start text-sm font-semibold text-[#32124f]">
            {{ t('reports.learningReview.amberMinimum') }}
            <input class="h-11 rounded-md border px-3" type="number" min="0" max="100" name="amberMinimum" [(ngModel)]="query.minCompletion" />
          </label>
          <p class="text-sm text-[#65596d] sm:col-span-2 xl:col-span-3">{{ t('reports.learningReview.class-assessment.help') }}</p>
        }
        @if (reportKey === 'grading-coverage' || reportKey === 'missing-frequency') {
          <p class="text-sm text-[#65596d] sm:col-span-2 xl:col-span-3">{{ t('reports.learningReview.' + reportKey + '.method') }}</p>
        }
        @if (reportKey === 'reading-completion' && (!query.courseIds.length || !query.assignmentIds.length)) {
          <p class="rounded-md border border-amber-200 bg-amber-50 px-3 py-2 text-sm text-amber-900 sm:col-span-2 xl:col-span-3">
            {{ t(!query.courseIds.length ? 'reports.learningReview.chooseCourseFirst' : 'reports.learningReview.chooseAssignments') }}
          </p>
        }
        <div class="flex items-end gap-2 sm:col-span-2 xl:col-span-3">
          <button class="rounded-md bg-[#32124f] px-4 py-2.5 text-sm font-semibold text-white disabled:opacity-50" type="submit" [disabled]="loading() || assignmentsLoading() || !valid()">
            {{ t('reports.learningReview.run') }}
          </button>
          <button class="rounded-md border border-[#d8d0df] bg-white px-4 py-2.5 text-sm font-semibold text-[#32124f] transition hover:bg-[#f5f0f7]" type="button" [disabled]="loading()" (click)="resetFilters()">
            {{ t('reports.clearFilters') }}
          </button>
        </div>
      </form>
      @if (error()) { <p class="m-5 rounded-md bg-red-50 p-3 text-sm text-red-700">{{ error() }}</p> }
      @if (loading() && !result()) {
        <div class="grid min-h-[360px] place-items-center" role="status">
          <div class="flex items-center gap-3 text-sm font-semibold text-[#5f5368]">
            <span class="h-7 w-7 animate-spin rounded-full border-2 border-[#e6dfea] border-t-[#6d3a91]"></span>
            {{ t('reports.loading') }}
          </div>
        </div>
      }
      @if (result(); as data) {
        @if (!data.aggregateAvailable) {
          <p class="m-5 rounded-md bg-amber-50 p-4 text-sm text-amber-800">{{ t('reports.learningReview.aggregateUnavailable') }}</p>
        } @else if (data.notice === 'select_assignments') {
          <p class="m-5 text-sm text-[#817589]">{{ t('reports.learningReview.chooseAssignments') }}</p>
        } @else {
          @if (reportKey === 'homework-achievement' && data.classSummary; as classes) {
            <section class="border-b border-[#eee8f1] p-5">
              <h4 class="font-semibold text-[#32124f]">{{ t('reports.learningReview.classSummary') }}</h4>
              <p class="mt-1 text-sm leading-6 text-[#65596d]">{{ t('reports.learningReview.classSummaryHelp') }}</p>
              <div class="mt-4 overflow-x-auto">
                <table class="w-full min-w-[600px] text-left text-sm">
                  <thead class="bg-[#f5f0f7] text-[#5d486b]"><tr>
                    <th scope="col" class="px-3 py-3">{{ t('reports.table.class') }}</th>
                    @for (subject of data.summarySubjects; track subject.id) {
                      <th scope="col" class="px-3 py-3">{{ subject.name }}</th>
                    }
                  </tr></thead>
                  <tbody class="divide-y divide-[#eee8f1]">
                    @for (row of classes; track row.grade + ':' + row.homeroom) {
                      <tr><th scope="row" class="px-3 py-3 font-semibold text-[#32124f]">{{ row.homeroom || '—' }}</th>
                        @for (cell of row.cells; track cell.subjectId) {
                          <td class="px-3 py-3">
                            @if (cell.students) {
                              <button type="button" class="text-left font-semibold text-[#6d3a91] underline underline-offset-4 disabled:opacity-50"
                                [disabled]="loading()" (click)="openClass(row, cell.subjectId)">
                                {{ cell.achievedStudents }} / {{ cell.students }} ({{ number(cell.rate) }})
                              </button>
                              <span class="mt-1 block text-xs text-[#817589]">{{ t('reports.learningReview.scoredStudents') }}: {{ cell.scoredStudents }} / {{ cell.students }}</span>
                            } @else { <span>—</span> }
                          </td>
                        }
                      </tr>
                    } @empty { <tr><td class="px-3 py-4" [attr.colspan]="(data.summarySubjects?.length || 0) + 1">{{ t('reports.noData') }}</td></tr> }
                  </tbody>
                </table>
              </div>
            </section>
          }
          @if (data.missingSummary?.length) {
            <section class="border-b border-[#eee8f1] p-5">
              <h4 class="font-semibold text-[#32124f]">{{ t('reports.learningReview.missing-frequency.summary') }}</h4>
              <div class="mt-3 max-h-80 overflow-auto">
                <table class="w-full text-left text-sm">
                  <thead class="sticky top-0 bg-[#f5f0f7]"><tr>
                    <th scope="col" class="px-3 py-2">{{ t('reports.table.grade') }}</th>
                    <th scope="col" class="px-3 py-2">{{ t('reports.table.class') }}</th>
                    <th scope="col" class="px-3 py-2">{{ t('reports.leadership.subaccounts') }}</th>
                    <th scope="col" class="px-3 py-2">{{ t('reports.learningReview.course') }}</th>
                    <th scope="col" class="px-3 py-2 text-right">{{ t('reports.learningReview.studentCount') }}</th>
                  </tr></thead>
                  <tbody class="divide-y divide-[#eee8f1]">
                    @for (row of data.missingSummary; track $index) {
                      <tr><td class="px-3 py-2">{{ row.grade ?? '—' }}</td><td class="px-3 py-2">{{ row.homeroom ?? '—' }}</td>
                        <td class="px-3 py-2">{{ subjectForCourse(row.course) }}</td>
                        <td class="px-3 py-2">{{ row.course ?? '—' }}</td><td class="px-3 py-2 text-right">{{ row.students }}</td></tr>
                    }
                  </tbody>
                </table>
              </div>
            </section>
          }
          @if (appliedQuery?.detailSubjectId) {
            <div class="flex flex-wrap items-center gap-3 px-5 pt-4 text-sm font-semibold text-[#32124f]">
              <span>{{ appliedQuery?.homeroom || '—' }} · {{ detailSubjectName() }}</span>
              <button type="button" class="text-[#6d3a91] underline" (click)="clearClass()" [disabled]="loading()">{{ t('reports.learningReview.allClasses') }}</button>
            </div>
          }
          <p class="px-5 py-3 text-sm font-semibold text-[#32124f]">{{ data.totalCount }} {{ t('reports.learningReview.results') }}</p>
          <div class="overflow-x-auto">
            <table class="w-full min-w-[780px] border-collapse text-left text-sm">
              <thead class="bg-[#f5f0f7] text-xs uppercase tracking-[0.08em] text-[#5d486b]"><tr>
                <th class="px-5 py-3">{{ t((reportKey === 'grading-coverage' || reportKey === 'class-assessment') ? 'reports.learningReview.course' : 'reports.learningReview.student') }}</th>
                @if (reportKey !== 'grading-coverage') {
                  <th class="px-3 py-3">{{ t('reports.table.grade') }}</th>
                  <th class="px-3 py-3">{{ t('reports.table.class') }}</th>
                }
                @if (reportKey === 'missing-frequency') { <th class="px-3 py-3">{{ t('reports.learningReview.course') }}</th> }
                @if (reportKey === 'class-assessment') { <th class="px-3 py-3 text-right">{{ t('reports.learningReview.studentCount') }}</th> }
                @if (reportKey === 'missing-frequency' || reportKey === 'reading-completion') {
                  <th class="px-3 py-3 text-right">{{ t('reports.learningReview.missing') }}</th>
                }
                @if (reportKey === 'missing-frequency' || reportKey === 'reading-completion' || reportKey === 'grading-coverage') {
                  <th class="px-3 py-3 text-right">{{ t('reports.learningReview.submitted') }}</th>
                }
                @if (reportKey === 'grading-coverage') { <th class="px-3 py-3 text-right">{{ t('reports.learningReview.graded') }}</th>
                  <th class="px-3 py-3 text-right">{{ t('reports.learningReview.offlineGraded') }}</th> }
                @if (reportKey === 'homework-achievement' || reportKey === 'class-assessment') {
                  <th class="px-3 py-3 text-right">{{ t('reports.learningReview.score') }}</th>
                }
                @if (reportKey === 'reading-completion' || reportKey === 'grading-coverage') {
                  <th class="px-3 py-3 text-right">{{ t('reports.learningReview.rate') }}</th>
                }
                @if (reportKey === 'grading-coverage' || reportKey === 'class-assessment') {
                  <th class="px-5 py-3">{{ t('reports.table.status') }}</th>
                }
              </tr></thead>
              <tbody class="divide-y divide-[#eee8f1]">
                @for (row of data.rows; track $index) {
                  <tr>
                    <td class="px-5 py-3 font-semibold text-[#32124f]">{{ row.name }}
                      @if (row.sisUserId) { <span class="block text-xs font-normal text-[#817589]">{{ row.sisUserId }}</span> }
                    </td>
                    @if (reportKey !== 'grading-coverage') { <td class="px-3 py-3">{{ row.grade ?? '—' }}</td><td class="px-3 py-3">{{ row.homeroom ?? '—' }}</td> }
                    @if (reportKey === 'missing-frequency') { <td class="px-3 py-3">{{ row.course ?? '—' }}</td> }
                    @if (reportKey === 'class-assessment') { <td class="px-3 py-3 text-right">{{ row.scoredStudents }}</td> }
                    @if (reportKey === 'missing-frequency' || reportKey === 'reading-completion') { <td class="px-3 py-3 text-right">{{ row.missing }}</td> }
                    @if (reportKey === 'missing-frequency' || reportKey === 'reading-completion' || reportKey === 'grading-coverage') { <td class="px-3 py-3 text-right">{{ row.submitted }}</td> }
                    @if (reportKey === 'grading-coverage') { <td class="px-3 py-3 text-right">{{ row.graded }}</td><td class="px-3 py-3 text-right">{{ row.offlineGraded }}</td> }
                    @if (reportKey === 'homework-achievement' || reportKey === 'class-assessment') { <td class="px-3 py-3 text-right">{{ number(row.score) }}</td> }
                    @if (reportKey === 'reading-completion' || reportKey === 'grading-coverage') { <td class="px-3 py-3 text-right">{{ number(row.rate) }}</td> }
                    @if (reportKey === 'grading-coverage' || reportKey === 'class-assessment') {
                      <td class="px-5 py-3">
                        <span class="rounded px-2 py-1" [class.bg-emerald-100]="row.status === 'green'"
                          [class.bg-amber-100]="row.status === 'amber'" [class.bg-red-100]="row.status === 'red'">
                          {{ t('reports.learningReview.status.' + row.status) }}
                        </span>
                      </td>
                    }
                  </tr>
                }
              </tbody>
            </table>
          </div>
          @if (!data.rows.length) { <p class="p-5 text-sm text-[#817589]">{{ t('reports.noData') }}</p> }
          @if (data.totalCount > 0) {
            <div class="no-print flex flex-wrap items-center justify-between gap-3 border-t border-[#eee8f1] px-5 py-4 text-sm text-[#5d486b]">
              <span>{{ t('pagination.page') }} {{ data.page }} / {{ totalPages() }} · {{ data.totalCount }} {{ t('reports.learningReview.results') }}</span>
              <div class="flex gap-2">
                <button class="rounded-md border border-[#d8d0df] px-3 py-2 font-semibold text-[#32124f] disabled:opacity-40" type="button" [disabled]="loading() || data.page <= 1" (click)="changePage(data.page - 1)">{{ t('pagination.previous') }}</button>
                <button class="rounded-md border border-[#d8d0df] px-3 py-2 font-semibold text-[#32124f] disabled:opacity-40" type="button" [disabled]="loading() || data.page >= totalPages()" (click)="changePage(data.page + 1)">{{ t('pagination.next') }}</button>
              </div>
            </div>
          }
        }
      }
    </section>
  `,
})
export class LearningReviewReportComponent implements OnInit, OnChanges, OnDestroy {
  @Input({ required: true }) reportKey!: LearningReportKey;
  @Input({ required: true }) academicYear = '';
  @Input({ required: true }) term = 'all';
  @Input({ required: true }) periodLabel = '';
  @Input() activityPeriod: ActivityPeriodSelection | null = null;
  private readonly reports = inject(LearningReportsService);
  private readonly language = inject(LanguageService);
  private readonly excel = inject(ReportExcelExportService);
  private readonly toast = inject(ToastService);
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  readonly options = signal<LearningReportOptions | null>(null);
  readonly assignments = signal<LearningAssignmentOption[]>([]);
  readonly assignmentsLoading = signal(false);
  courseChoices() {
    return this.availableCourses().map(course => ({ value: course.id, label: course.name }));
  }
  private availableCourses() {
    const ids = new Set(this.selectedSubaccountOptions(this.query.subaccountIds).flatMap(account => account.accountIds));
    return (this.options()?.courses ?? []).filter(course => !ids.size || (course.accountIds ?? []).some(id => ids.has(id)));
  }
  readonly subaccountChoices = computed(() => (this.options()?.subaccounts ?? [])
    .map(account => ({ value: account.id, label: account.name })));
  private availableGroups() {
    const selected = new Set(this.query.courseIds);
    return [...new Set(this.availableCourses().filter(course => !selected.size || selected.has(course.id))
      .flatMap(course => course.groups ?? []))].sort((a, b) => a.localeCompare(b));
  }
  groupChoices() {
    const { assessmentCategory } = this.query;
    return this.availableGroups().filter(group => assessmentCategory === 'all' ||
      (!this.options()?.groupCategories || this.options()?.groupCategories[group]?.includes(assessmentCategory))).map(group => ({ value: group, label: group }));
  }
  subjectForCourse(name: string | null): string {
    const id = this.options()?.courses.find(course => course.name === name)?.accountIds?.[0];
    return this.options()?.subaccounts.find(account => id !== undefined && account.accountIds.includes(id))?.name ?? '—';
  }
  readonly assignmentChoices = computed(() => {
    const courses = new Map((this.options()?.courses ?? []).map(course => [course.id, course.name]));
    return this.assignments().map(assignment => ({
      value: assignment.id, label: assignment.name, detail: courses.get(assignment.courseId),
    }));
  });
  readonly result = signal<LearningReportResult | null>(null);
  readonly totalPages = computed(() => Math.max(1,
    Math.ceil((this.result()?.totalCount ?? 0) / (this.result()?.pageSize ?? 15))));
  readonly loading = signal(false);
  readonly exporting = signal(false);
  readonly error = signal<string | null>(null);
  query: LearningReportQuery = this.defaultQuery();
  private loadedKey: LearningReportKey | null = null;
  private requestVersion = 0;
  appliedQuery: LearningReportQuery | null = null;
  assignmentSearch = '';
  private assignmentRequestVersion = 0;
  private assignmentTimer?: ReturnType<typeof setTimeout>;

  ngOnInit(): void {
    this.reports.options().subscribe({
      next: value => { this.options.set(value); this.initializeReport(); },
      error: () => this.error.set(this.t('reports.loadError')),
    });
  }
  ngOnChanges(): void {
    if (this.loadedKey && this.loadedKey !== this.reportKey) this.initializeReport();
    else if (this.loadedKey) {
      this.query.academicYear = this.academicYear;
      this.query.term = this.term;
      Object.assign(this.query, normalizeActivityPeriod(this.academicYear, this.activityPeriod ?? this.query));
      this.query.page = 1;
      this.syncQueryToUrl();
      this.fetchPage();
    }
  }
  ngOnDestroy(): void {
    if (this.assignmentTimer) clearTimeout(this.assignmentTimer);
    this.assignmentRequestVersion++;
    this.requestVersion++;
  }
  t(key: string): string { return this.language.t(key); }
  number(value: number | null): string { return value === null ? '—' : `${value.toFixed(1)}%`; }
  weekLabel(query: LearningReportQuery): string {
    return activityWeeks(query.academicYear).find(week => week.value === query.weekStart)?.label
      ?? this.t('reports.activityPeriod.allWeeks');
  }
  activityPeriodLabel(query: LearningReportQuery): string {
    return `${this.t('reports.learningReview.month')}: ${query.month ?? this.t('reports.learningReview.allMonths')} · ${this.t('reports.activityPeriod.week')}: ${this.weekLabel(query)}`;
  }
  valid(): boolean {
    return !!this.academicYear && this.query.maxMissing >= 0 && this.query.minScore >= 0 && this.query.minScore <= 100
      && this.query.minCompletion >= 0 && this.query.minCompletion <= 100
      && (this.reportKey !== 'class-assessment' || this.query.minCompletion <= this.query.minScore &&
        (this.query.assessmentCategory !== 'all' || this.query.assignmentIds.length > 0))
      && (this.reportKey !== 'reading-completion' ||
        (this.query.courseIds.length > 0 && this.query.assignmentIds.length > 0));
  }
  selectCourses(values: Array<string | number>): void {
    this.query.courseIds = values.map(Number);
    this.refreshDependentFilters();
  }
  selectSubaccounts(values: Array<string | number>): void {
    this.query.subaccountIds = values.map(Number);
    this.refreshDependentFilters();
  }
  private refreshDependentFilters(): void {
    const courseIds = new Set(this.availableCourses().map(course => course.id));
    this.query.courseIds = this.query.courseIds.filter(id => courseIds.has(id));
    const categories = this.availableGroups().flatMap(group => this.options()?.groupCategories?.[group] ?? []);
    if (this.options()?.groupCategories && !categories.includes(this.query.assessmentCategory)) {
      this.query.assessmentCategory = 'all';
    }
    const groups = new Set(this.groupChoices().map(group => group.value));
    this.query.assignmentGroupNames = this.query.assignmentGroupNames.filter(group => groups.has(group));
    this.query.detailSubjectId = null; this.query.grade = null; this.query.homeroom = null;
    this.assignmentSearch = '';
    this.onCoursesChange();
  }
  selectedSubaccountOptionIds(): number[] {
    return this.selectedSubaccountOptions(this.query.subaccountIds).map(account => account.id);
  }
  categoryChoices(): LearningReportQuery['assessmentCategory'][] {
    const options = this.options();
    const categories = options?.groupCategories
      ? this.availableGroups().flatMap(group => options.groupCategories[group] ?? [])
      : options?.assessmentCategories;
    return assessmentCategoryChoices(categories, this.query.assessmentCategory);
  }
  selectGroups(values: Array<string | number>): void {
    this.query.assignmentGroupNames = values.map(String);
    this.onCoursesChange();
  }
  selectCategory(category: LearningReportQuery['assessmentCategory']): void {
    this.query.assessmentCategory = category;
    this.query.assignmentGroupNames = [];
    this.query.detailSubjectId = null; this.query.grade = null; this.query.homeroom = null;
    this.onCoursesChange();
  }
  openClass(row: HomeworkSummaryClass, subjectId: number): void {
    if (!this.appliedQuery) return;
    this.query = { ...structuredClone(this.appliedQuery), detailSubjectId: subjectId, grade: row.grade, homeroom: row.homeroom, page: 1 };
    this.syncQueryToUrl(); this.fetchPage();
  }
  clearClass(): void {
    if (!this.appliedQuery) return;
    this.query = { ...structuredClone(this.appliedQuery), detailSubjectId: null, grade: null, homeroom: null, page: 1 };
    this.syncQueryToUrl(); this.fetchPage();
  }
  detailSubjectName(): string {
    return this.options()?.subaccounts.find(subject => subject.id === this.appliedQuery?.detailSubjectId)?.name || '';
  }
  selectAssignments(values: Array<string | number>): void {
    this.query.assignmentIds = values.map(Number);
  }
  usesAssignmentPicker(): boolean { return this.reportKey === 'reading-completion' || this.reportKey === 'class-assessment'; }
  searchAssignments(search: string): void {
    this.assignmentSearch = search;
    this.onCoursesChange();
  }
  onCoursesChange(): void {
    const selected = this.query.courseIds;
    const version = ++this.assignmentRequestVersion;
    if (this.assignmentTimer) clearTimeout(this.assignmentTimer);
    if (!this.usesAssignmentPicker()) { this.assignmentsLoading.set(false); return; }
    if (!selected.length) {
      this.assignmentsLoading.set(false);
      this.assignments.set([]);
      this.query.assignmentIds = [];
      return;
    }
    this.assignmentsLoading.set(true);
    this.assignmentTimer = setTimeout(() => {
      const allowedGroups = this.query.assignmentGroupNames.length ? this.query.assignmentGroupNames :
        this.query.assessmentCategory === 'all' ? [] : this.groupChoices().map(group => group.value);
      this.reports.assignments(selected, allowedGroups, this.assignmentSearch, this.query.assignmentIds).subscribe({
        next: items => {
          if (version !== this.assignmentRequestVersion) return;
          this.assignmentsLoading.set(false);
          this.assignments.set(items);
          const ids = new Set(items.map(item => item.id));
          this.query.assignmentIds = this.query.assignmentIds.filter(id => ids.has(id));
        },
        error: () => {
          if (version !== this.assignmentRequestVersion) return;
          this.assignmentsLoading.set(false);
          this.error.set(this.t('reports.loadError'));
        },
      });
    }, 250);
  }
  run(): void {
    if (!this.valid()) return;
    this.query.page = 1;
    this.syncQueryToUrl();
    this.fetchPage();
  }
  resetFilters(): void {
    if (this.assignmentTimer) clearTimeout(this.assignmentTimer);
    this.assignmentRequestVersion++;
    this.requestVersion++;
    this.assignments.set([]);
    this.assignmentsLoading.set(false);
    this.error.set(null);
    this.appliedQuery = null;
    this.query = {
      ...this.defaultQuery(),
      reportKey: this.reportKey,
      academicYear: this.academicYear,
      term: this.term,
    };
    this.syncQueryToUrl();
    if (this.usesAssignmentPicker()) {
      this.result.set(null);
      this.loading.set(false);
      return;
    }
    this.fetchPage();
  }
  changePage(page: number): void {
    if (page < 1 || page > this.totalPages() || this.loading()) return;
    if (this.appliedQuery && JSON.stringify({ ...this.appliedQuery, page: 1 }) !==
      JSON.stringify({ ...this.query, page: 1 })) {
      this.run();
      return;
    }
    this.query.page = page;
    this.syncQueryToUrl();
    this.fetchPage();
  }
  aiReportEvidence(): StandardAiEvidence | null {
    const data = this.result();
    const applied = this.appliedQuery;
    if (this.loading() || this.error() || !data?.aggregateAvailable || !applied) return null;
    const summary = this.t('reports.aiReport.summary');
    const charts = [];
    if (data.totalCount) {
      charts.push(summaryEvidence('learning-review-summary', summary, [
        [this.t('reports.learningReview.results'), data.totalCount],
      ]));
      if (this.reportKey === 'missing-frequency' || this.reportKey === 'reading-completion') {
        const submitted = data.rows.reduce((sum, row) => sum + row.submitted, 0);
        const missing = data.rows.reduce((sum, row) => sum + row.missing, 0);
        charts.push(summaryEvidence('learning-activities', this.t('reports.aiReport.currentPage'), [
          [this.t('reports.learningReview.submitted'), submitted],
          [this.t('reports.learningReview.missing'), missing],
        ]));
      }
    }
    const subjects = new Map(data.summarySubjects?.map(subject => [subject.id, subject.name]));
    const classCells = (data.classSummary ?? []).flatMap(row => row.cells.filter(cell => cell.students)
      .map(cell => ({ ...cell, label: [row.homeroom || row.grade, subjects.get(cell.subjectId)].filter(Boolean).join(' · ') })));
    charts.push(reportEvidence('homework-classes', this.t('reports.learningReview.classSummary'), classCells, cell => cell.label, [
      [this.t('reports.table.students'), cell => cell.students],
      [this.t('reports.learningReview.scoredStudents'), cell => cell.scoredStudents],
      [this.t('reports.learningReview.rate'), cell => cell.rate, '%'],
    ]));
    if (this.reportKey === 'grading-coverage') {
      charts.push(reportEvidence('grading-courses', `${this.t('reports.learningReview.course')} · ${this.t('reports.aiReport.currentPage')}`,
        data.rows, row => row.name, [
          [this.t('reports.learningReview.submitted'), row => row.submitted],
          [this.t('reports.learningReview.graded'), row => row.graded],
          [this.t('reports.learningReview.rate'), row => row.rate, '%'],
        ]));
    }
    return {
      filters: this.appliedExportFilters(applied).filter(([, value]) => value !== '—'),
      charts,
    };
  }

  async exportExcel(): Promise<void> {
    const applied = this.appliedQuery;
    if (!applied || this.exporting()) return;
    this.exporting.set(true);
    try {
      const rows = await this.excel.collectPages(async (page, pageSize) => {
        const response = await firstValueFrom(this.reports.run({ ...applied, page, pageSize, export: true }));
        return {
          items: response.rows,
          totalCount: response.totalCount,
          totalPages: Math.ceil(response.totalCount / response.pageSize),
        };
      });
      const title = this.t(`reports.learningReview.${this.reportKey}.title`);
      await this.excel.download({
        fileName: `${title}-${this.academicYear}-${this.term}`,
        title,
        period: this.periodLabel,
        filters: this.appliedExportFilters(applied),
        columns: [
          { header: this.t((this.reportKey === 'grading-coverage' || this.reportKey === 'class-assessment') ? 'reports.learningReview.course' : 'reports.learningReview.student'), value: row => row.name },
          { header: 'SIS ID', value: row => row.sisUserId },
          { header: this.t('reports.leadership.subaccounts'), value: row => row.course ? this.subjectForCourse(row.course) : null },
          { header: this.t('reports.learningReview.course'), value: row => row.course },
          { header: this.t('reports.table.grade'), value: row => row.grade },
          { header: this.t('reports.table.class'), value: row => row.homeroom },
          { header: this.t('reports.learningReview.missing'), value: row => row.missing },
          { header: this.t('reports.learningReview.submitted'), value: row => row.submitted },
          { header: this.t('reports.learningReview.graded'), value: row => row.graded },
          { header: this.t('reports.learningReview.offlineGraded'), value: row => this.reportKey === 'grading-coverage' ? row.offlineGraded : null },
          { header: this.t('reports.learningReview.studentCount'), value: row => this.reportKey === 'class-assessment' ? row.scoredStudents : null },
          { header: this.t('reports.learningReview.score'), value: row => row.score, format: 'percentage' },
          { header: this.t('reports.learningReview.rate'), value: row => row.rate, format: 'percentage' },
          { header: this.t('reports.table.status'), value: row => this.t(`reports.learningReview.status.${row.status}`) },
        ],
        rows,
      });
    } catch (error) {
      this.toast.error(this.t(error instanceof ReportExportLimitError ? 'reports.exportLimit' : 'reports.exportError'));
    } finally {
      this.exporting.set(false);
    }
  }
  private appliedExportFilters(applied: LearningReportQuery): Array<[string, string | number]> {
    const courseNames = (this.options()?.courses ?? [])
      .filter(course => applied.courseIds.includes(course.id)).map(course => course.name);
    const subaccountNames = this.selectedSubaccountOptions(applied.subaccountIds)
      .map(account => account.name);
    const assignmentNames = this.assignments()
      .filter(assignment => applied.assignmentIds.includes(assignment.id)).map(assignment => assignment.name);
    return [
      [this.t('reports.learningReview.month'), applied.month ?? this.t('reports.learningReview.allMonths')],
      [this.t('reports.activityPeriod.week'), this.weekLabel(applied)],
      [this.t('reports.learningReview.courses'), courseNames.length ? courseNames.join(', ') : this.t('reports.learningReview.allCoursesShort')],
      [this.t('reports.leadership.subaccounts'), subaccountNames.length ? subaccountNames.join(', ') : this.t('reports.leadership.allSubaccounts')],
      [this.t('reports.leadership.assessmentCategory'), this.t('reports.leadership.category.' + applied.assessmentCategory)],
      [this.t('reports.learningReview.assignmentGroups'), applied.assignmentGroupNames.length ? applied.assignmentGroupNames.join(', ') : this.t('reports.learningReview.allGroupsShort')],
      [this.t('reports.learningReview.assignments'), assignmentNames.length ? assignmentNames.join(', ') : this.t('reports.learningReview.noAssignmentsSelected')],
      [this.t('reports.learningReview.maxMissing'), applied.maxMissing],
      [this.t('reports.learningReview.minScore'), applied.minScore],
      [this.t('reports.table.class'), applied.homeroom || this.t('reports.learningReview.allClasses')],
      [this.t('reports.leadership.subaccounts'), this.options()?.subaccounts.find(subject => subject.id === applied.detailSubjectId)?.name || '—'],
      [this.t('reports.learningReview.minRate'), applied.minCompletion],
    ];
  }

  private fetchPage(): void {
    if (!this.valid()) { this.result.set(null); this.loading.set(false); return; }
    const version = ++this.requestVersion;
    const query = { ...this.query, reportKey: this.reportKey, academicYear: this.academicYear, term: this.term };
    this.loading.set(true);
    this.error.set(null);
    this.reports.run(query).subscribe({
      next: value => {
        if (version !== this.requestVersion) return;
        this.appliedQuery = { ...query, page: value.page };
        this.result.set(value);
        this.loading.set(false);
        if (value.page !== query.page) {
          this.query.page = value.page;
          this.syncQueryToUrl();
        }
      },
      error: () => { if (version === this.requestVersion) { this.error.set(this.t('reports.loadError')); this.loading.set(false); } },
    });
  }
  private initializeReport(): void {
    if (!this.reportKey) return;
    this.requestVersion++;
    this.loadedKey = this.reportKey;
    this.appliedQuery = null;
    this.result.set(null);
    this.error.set(null);
    this.query = this.queryFromUrl();
    this.onCoursesChange();
    if (this.valid()) this.fetchPage();
    else this.loading.set(false);
  }
  private queryFromUrl(): LearningReportQuery {
    const defaults = this.defaultQuery();
    const params = this.route.snapshot.queryParamMap;
    const query = { ...defaults, reportKey: this.reportKey, academicYear: this.academicYear, term: this.term };
    if (params.get('lrReport') !== this.reportKey) return query;
    query.courseIds = this.idsFromUrl(params, 'lrCourse', 100);
    query.subaccountIds = this.idsFromUrl(params, 'lrSubaccount', 100);
    query.assignmentIds = this.idsFromUrl(params, 'lrAssignment', 200);
    query.assignmentGroupNames = [...new Set(params.getAll('lrGroup')
      .map(value => value.trim()).filter(value => value.length > 0 && value.length <= 255))].slice(0, 100);
    const category = params.get('lrCategory');
    if (isAssessmentCategory(category)) query.assessmentCategory = category;
    query.month = params.has('lrMonth') ? this.numberFromUrl(params, 'lrMonth', 0, 1, 12, true) || null : null;
    query.weekStart = params.get('lrWeekStart');
    Object.assign(query, normalizeActivityPeriod(this.academicYear, query));
    if (this.activityPeriod) Object.assign(query, this.activityPeriod);
    query.maxMissing = this.numberFromUrl(params, 'lrMaxMissing', defaults.maxMissing, 0, 1000, true);
    query.minScore = this.numberFromUrl(params, 'lrMinScore', defaults.minScore, 0, 100);
    query.minCompletion = this.numberFromUrl(params, 'lrMinCompletion', defaults.minCompletion, 0, 100);
    query.page = this.numberFromUrl(params, 'lrPage', 1, 1, 100000, true);
    query.detailSubjectId = this.idsFromUrl(params, 'lrDetailSubject', 1)[0] || null;
    query.grade = /^(?:[1-9]|1[0-2])$/.test(params.get('lrGrade') || '') ? params.get('lrGrade') : null;
    query.homeroom = params.get('lrClass')?.slice(0, 100) || null;
    return query;
  }
  private idsFromUrl(params: ParamMap, name: string, limit: number): number[] {
    return [...new Set(params.getAll(name).map(Number)
      .filter(value => Number.isSafeInteger(value) && value > 0))].slice(0, limit);
  }
  private selectedSubaccountOptions(ids: number[]) {
    const selected = new Set(ids);
    return (this.options()?.subaccounts ?? []).filter(account =>
      selected.has(account.id) || account.accountIds.some(id => selected.has(id)));
  }
  private numberFromUrl(params: ParamMap, name: string, fallback: number,
    min: number, max: number, integer = false): number {
    const raw = params.get(name);
    if (raw === null) return fallback;
    const value = Number(raw);
    return Number.isFinite(value) && value >= min && value <= max && (!integer || Number.isInteger(value))
      ? value : fallback;
  }
  private syncQueryToUrl(): void {
    void this.router.navigate([], {
      relativeTo: this.route,
      queryParams: {
        report: this.reportKey,
        ...(this.activityPeriod ? { activityMonth: this.activityPeriod.month, activityWeekStart: this.activityPeriod.weekStart } : {}),
        lrReport: this.reportKey,
        lrCourse: this.query.courseIds.length ? this.query.courseIds : null,
        lrSubaccount: this.query.subaccountIds.length ? this.query.subaccountIds : null,
        lrCategory: this.query.assessmentCategory === 'all' ? null : this.query.assessmentCategory,
        lrGroup: this.query.assignmentGroupNames.length ? this.query.assignmentGroupNames : null,
        lrAssignment: this.query.assignmentIds.length ? this.query.assignmentIds : null,
        lrMonth: this.query.month,
        lrWeekStart: this.query.weekStart,
        lrMaxMissing: this.query.maxMissing,
        lrMinScore: this.query.minScore,
        lrMinCompletion: this.query.minCompletion,
        lrPage: this.query.page > 1 ? this.query.page : null,
        lrDetailSubject: this.query.detailSubjectId || null,
        lrGrade: this.query.grade || null,
        lrClass: this.query.homeroom || null,
      },
      queryParamsHandling: 'merge',
      replaceUrl: true,
    });
  }
  private defaultQuery(): LearningReportQuery {
    return { reportKey: 'missing-frequency', academicYear: '', term: 'all', month: null, weekStart: null,
      courseIds: [], subaccountIds: [], assignmentIds: [], maxMissing: 2, minScore: 80, minCompletion: this.reportKey === 'class-assessment' ? 65 : this.reportKey === 'reading-completion' ? 100 : 90,
      assignmentGroupNames: [], assessmentCategory: 'all', page: 1,
      ...(this.activityPeriod ?? {}),
    };
  }
}
