import { DecimalPipe } from '@angular/common';
import { HttpClient, HttpContext } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { catchError, map, of, startWith, switchMap } from 'rxjs';
import { ReportExcelExportService, ReportExportCell } from '../reports/report-excel-export.service';
import { ReportExportButtonComponent } from '../reports/report-export-button.component';
import { ToastService } from '../core/toast/toast.service';
import { BASE_PATH } from '../api/variables';
import { LanguageService } from '../core/language/language.service';
import { SKIP_GLOBAL_API_LOADING } from '../core/loading/api-loading.interceptor';

interface SchoolYear {
  id: string;
  name: string;
  grades: string[];
}

interface GradebookItem {
  item: string;
  semester: string;
  stage: string;
  periodName: string | null;
  students: number;
  average: number | null;
  maxScore: number | null;
  ratings: { letter: string; count: number }[];
}

interface PrimaryStudent { id: number; fullName: string; studentCode: string; homeroom: string | null }
interface PrimaryMark {
  subject: string; gradeItem: string; semester: string; stage: string; periodName: string | null;
  score: number | null; letter: string | null; maxScore: number | null; comment: string | null;
}
interface PrimaryWarning { student: PrimaryStudent; status: string; progress: string }
interface PrimaryCohort { homerooms: string[]; subjects: Array<{ id: string; name: string }> }
interface Summary {
  students: number;
  subjects: { id: string; name: string; items: GradebookItem[] }[];
  warnings: PrimaryWarning[] | null;
  marks: Array<{ student: PrimaryStudent; mark: PrimaryMark }> | null;
}

type LoadState<T> = { state: 'ready'; data: T } | { state: 'idle' | 'loading' | 'error' };

const semesters = ['BEGIN', 'SEMESTER_1', 'SEMESTER_2', 'FULL_YEAR'];
const stages = ['MIDDLE', 'FINAL', 'FULL'];

@Component({
  selector: 'app-sis-transcript-summary',
  imports: [DecimalPipe, FormsModule, RouterLink, ReportExportButtonComponent],
  template: `
    <section>
      <header class="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h2 class="text-2xl font-semibold text-[#32124f]">{{ t(gradebook() ? 'sis.primaryGradebook' : 'sis.summaryTitle') }}</h2>
          <p class="mt-2 max-w-3xl text-[#6f6877]">{{ t(gradebook() ? 'sis.primaryGradebookHelp' : 'sis.summaryDescription') }}</p>
        </div>
        <app-report-export-button [exporting]="exporting()" [disabled]="summary().state !== 'ready'" (exportRequested)="exportExcel()" />
      </header>

      @let available = catalog();
      <form class="mt-6 flex flex-wrap items-end gap-4 rounded-xl border border-[#ded6e3] bg-white p-5 text-sm font-semibold" (ngSubmit)="load()">
        @if (available.state === 'error') {
          <div role="alert" class="text-sm text-[#8b2727]">
            {{ t('sis.error') }}
            <button type="button" class="ml-2 font-semibold underline" (click)="retryCatalog()">{{ t('sis.retry') }}</button>
          </div>
        } @else if (available.state === 'ready' && !available.data.length) {
          <p role="status" class="text-sm text-[#65596d]">{{ t('sis.summaryEmpty') }}</p>
        } @else {
          <label class="block min-w-48">
            <span class="text-xs font-bold uppercase tracking-[0.1em] text-[#74677c]">{{ t('transcript.schoolYear') }}</span>
            <select class="mt-2 block w-full rounded-lg border border-[#d8cede] bg-white px-4 py-3 text-sm font-semibold text-[#32124f]"
              [ngModel]="yearId()" name="schoolYear" (ngModelChange)="changeYear($event)" [disabled]="available.state !== 'ready'">
              <option value="">{{ t('transcript.chooseYear') }}</option>
              @if (available.state === 'ready') {
                @for (year of available.data; track year.id) { <option [value]="year.id">{{ year.name }}</option> }
              }
            </select>
          </label>
          <label class="block min-w-48">
            <span class="text-xs font-bold uppercase tracking-[0.1em] text-[#74677c]">{{ t('transcript.grade') }}</span>
            <select class="mt-2 block w-full rounded-lg border border-[#d8cede] bg-white px-4 py-3 text-sm font-semibold text-[#32124f]"
              [ngModel]="grade()" name="grade" (ngModelChange)="changeGrade($event)" [disabled]="!yearId()">
              <option value="">{{ t('transcript.chooseGrade') }}</option>
              @for (level of grades(); track level) { <option [value]="level">{{ level }}</option> }
            </select>
          </label>
          @let choices = cohort();
          @if (choices.state === 'error') {
            <p role="alert">{{ t('sis.error') }} <button class="underline" type="button" (click)="retryCohort()">{{ t('sis.retry') }}</button></p>
          } @else if (choices.state === 'ready') {
            <label class="grid gap-2">{{ t('reports.table.class') }}
              <select class="rounded-lg border border-[#d8cede] bg-white px-4 py-3" name="homeroom"
                [ngModel]="homeroom()" (ngModelChange)="homeroom.set($event); clearResult()">
                <option value="">{{ t('reports.leadership.allHomerooms') }}</option>
                @for (room of choices.data.homerooms; track room) { <option [value]="room">{{ room }}</option> }
              </select>
            </label>
            @if (gradebook()) {
              <label class="grid gap-2">{{ t('sis.subject') }}
                <select class="rounded-lg border border-[#d8cede] bg-white px-4 py-3" name="subject"
                  [ngModel]="subjectId()" (ngModelChange)="subjectId.set($event); clearResult()">
                  <option value="">—</option>
                  @for (subject of choices.data.subjects; track subject.id) { <option [value]="subject.id">{{ subject.name }}</option> }
                </select>
              </label>
            }
          }
          <button type="submit" class="rounded-lg bg-[#32124f] px-5 py-3 text-sm font-semibold text-white disabled:opacity-40"
            [disabled]="choices.state !== 'ready' || (gradebook() && !subjectId()) || summary().state === 'loading'">{{ t('transcript.loadSummary') }}</button>
        }
        @if (!gradebook()) {
          <a routerLink="/transcripts/sis" class="py-3 text-sm font-semibold text-[#6d3a91] hover:underline">{{ t('transcript.chooseStudent') }}</a>
        }
      </form>

      @let result = summary();
      @if (result.state === 'loading' || available.state === 'loading') {
        <p role="status" class="mt-5 text-sm text-[#65596d]">{{ t('transcript.loadingSummary') }}</p>
      } @else if (result.state === 'error') {
        <div role="alert" class="mt-5 rounded-lg border border-[#efcaca] bg-[#fff8f7] p-4 text-sm text-[#8b2727]">
          {{ t('sis.error') }}
          <button type="button" class="ml-2 font-semibold underline" (click)="load()">{{ t('sis.retry') }}</button>
        </div>
      } @else if (result.state === 'ready') {
        @if (gradebook()) {
          <div class="mt-5 max-h-[64vh] overflow-auto rounded-lg border border-[#ded6e3] bg-white">
            <table class="w-full min-w-[46rem] text-left text-sm">
              <thead class="sticky top-0 bg-[#f6f0f9]"><tr>
                <th scope="col" class="px-4 py-3">{{ t('reports.table.student') }}</th>
                <th scope="col" class="px-4 py-3">{{ t('reports.table.class') }}</th>
                <th scope="col" class="px-4 py-3">{{ t('transcript.term') }}</th>
                <th scope="col" class="px-4 py-3">{{ t('sis.item') }}</th>
                <th scope="col" class="px-4 py-3">{{ t('sis.result') }}</th>
                <th scope="col" class="px-4 py-3">{{ t('sis.comment') }}</th>
              </tr></thead>
              <tbody class="divide-y divide-[#ebe2f1]">
                @for (row of result.data.marks; track $index) {
                  <tr><td class="px-4 py-3">
                    <a class="font-semibold text-[#6d3a91] hover:underline" [routerLink]="['/students', row.student.id]" [queryParams]="{section: 'learning'}">{{ row.student.fullName }}</a>
                    <span class="block text-xs">{{ row.student.studentCode }}</span>
                  </td><td class="px-4 py-3">{{ row.student.homeroom ?? '—' }}</td>
                  <td class="px-4 py-3">{{ period(row.mark) }}</td><td class="px-4 py-3">{{ row.mark.gradeItem }}</td>
                  <td class="whitespace-nowrap px-4 py-3">{{ row.mark.score ?? row.mark.letter ?? '—' }}@if (row.mark.score !== null && row.mark.maxScore !== null) { / {{ row.mark.maxScore }} }</td>
                  <td class="whitespace-pre-wrap px-4 py-3">{{ row.mark.comment || '—' }}</td></tr>
                } @empty { <tr><td colspan="6" class="p-5 text-center">{{ t('sis.summaryEmpty') }}</td></tr> }
              </tbody>
            </table>
          </div>
        } @else {
        @if (result.data.warnings; as warnings) {
          <section class="mt-5 rounded-lg border border-[#ded6e3] bg-white p-5">
            <h3 class="font-semibold text-[#32124f]">{{ t('sis.warningTitle') }}</h3>
            <p class="mt-1 text-sm text-[#65596d]">{{ t('sis.warningHelp') }}</p>
            <ul class="mt-3 divide-y divide-[#ebe2f1]">
              @for (row of warnings; track row.student.id) {
                <li class="flex flex-wrap justify-between gap-2 py-2 text-sm">
                  <a class="font-semibold text-[#6d3a91] hover:underline" [routerLink]="['/students', row.student.id]"
                    [queryParams]="{section: 'support'}">{{ row.student.fullName }} · {{ row.student.homeroom ?? '—' }}</a>
                  <span>{{ t('support.status.' + row.status) }} · {{ t('support.progress.' + row.progress) }}</span>
                </li>
              } @empty { <li class="py-2 text-sm text-[#65596d]">{{ t('sis.warningEmpty') }}</li> }
            </ul>
          </section>
        }
        @if (result.data.subjects.length) {
          <dl class="mt-6 flex flex-wrap gap-x-8 gap-y-2 rounded-lg border border-[#ded6e3] bg-white px-5 py-4 text-sm text-[#65596d]">
            <div class="flex items-baseline gap-2">
              <dt class="text-[0.68rem] font-bold uppercase tracking-[0.1em] text-[#817589]">{{ t('transcript.studentsCovered') }}</dt>
              <dd class="text-[1.75rem] font-semibold text-[#32124f]">{{ result.data.students | number }}</dd>
            </div>
            <div class="flex items-baseline gap-2">
              <dt class="text-[0.68rem] font-bold uppercase tracking-[0.1em] text-[#817589]">{{ t('transcript.subjects') }}</dt>
              <dd class="text-[1.75rem] font-semibold text-[#32124f]">{{ result.data.subjects.length | number }}</dd>
            </div>
          </dl>

          @for (subject of result.data.subjects; track subject.id) {
            <section class="mt-5 overflow-hidden rounded-lg border border-[#ded6e3] bg-white">
              <h3 class="border-b border-[#ded6e3] bg-[#f6f0f9] px-4 py-3 text-lg font-semibold text-[#32124f]">{{ subject.name }}</h3>
              <div class="overflow-x-auto">
                <table class="w-full min-w-[40rem] text-left text-sm">
                  <thead class="border-b border-[#ebe2f1] text-[#65596d]">
                    <tr>
                      <th scope="col" class="px-4 py-3">{{ t('transcript.term') }}</th>
                      <th scope="col" class="px-4 py-3">{{ t('sis.item') }}</th>
                      <th scope="col" class="px-4 py-3 text-right">{{ t('sis.summaryStudents') }}</th>
                      <th scope="col" class="px-4 py-3">{{ t('sis.summaryAverage') }}</th>
                      <th scope="col" class="px-4 py-3">{{ t('sis.summaryRatings') }}</th>
                    </tr>
                  </thead>
                  <tbody class="divide-y divide-[#ebe2f1]">
                    @for (item of subject.items; track $index) {
                      <tr class="even:bg-[#fbfafc]">
                        <td class="px-4 py-3 text-[#65596d]">{{ period(item) }}</td>
                        <th scope="row" class="px-4 py-3 font-semibold text-[#32124f]">{{ item.item }}</th>
                        <td class="px-4 py-3 text-right tabular-nums text-[#65596d]">{{ item.students | number }}</td>
                        <td class="whitespace-nowrap px-4 py-3 font-semibold tabular-nums text-[#32124f]">
                          @if (item.average !== null) {
                            {{ item.average | number:'1.0-2' }}@if (item.maxScore !== null) { / {{ item.maxScore | number:'1.0-2' }} }
                          } @else { — }
                        </td>
                        <td class="px-4 py-3 text-[#65596d]">
                          @for (rating of item.ratings; track rating.letter) {
                            <span class="me-3 inline-block"><strong class="text-[#32124f]">{{ rating.letter }}</strong> ({{ rating.count | number }})</span>
                          } @empty { — }
                        </td>
                      </tr>
                    }
                  </tbody>
                </table>
              </div>
            </section>
          }
        } @else {
          <p role="status" class="mt-5 rounded-lg border border-[#ded6e3] bg-white p-5 text-sm text-[#65596d]">{{ t('sis.summaryEmpty') }}</p>
        }
        }
      }
    </section>
  `,
})
export class SisTranscriptSummaryComponent {
  private readonly http = inject(HttpClient);
  private readonly language = inject(LanguageService);
  private readonly excel = inject(ReportExcelExportService);
  private readonly toast = inject(ToastService);
  readonly gradebook = input(false);
  readonly includeWarnings = input(false);
  readonly exporting = signal(false);
  private readonly url = inject(BASE_PATH) + '/api/transcripts/sis/summary';
  private readonly catalogAttempt = signal(0);
  private readonly selection = signal<{ schoolYearId: string; gradeLevel: string; homeroom: string; subjectId: string;
    includeMarks: boolean; includeWarnings: boolean } | null>(null);
  private readonly cohortSelection = signal<{ schoolYearId: string; gradeLevel: string; attempt: number } | null>(null);
  readonly homeroom = signal('');
  readonly subjectId = signal('');
  readonly yearId = signal('');
  readonly grade = signal('');

  readonly catalog = toSignal(toObservable(this.catalogAttempt).pipe(
    switchMap(() => this.http.get<SchoolYear[]>(this.url + '/catalog', { context: this.context() }).pipe(
      map(data => ({ state: 'ready', data }) as const),
      startWith<LoadState<SchoolYear[]>>({ state: 'loading' }),
      catchError(() => of<LoadState<SchoolYear[]>>({ state: 'error' })),
    )),
  ), { initialValue: { state: 'loading' } as LoadState<SchoolYear[]> });

  readonly grades = computed(() => {
    const catalog = this.catalog();
    return catalog.state === 'ready' ? catalog.data.find(year => year.id === this.yearId())?.grades ?? [] : [];
  });

  readonly cohort = toSignal(toObservable(this.cohortSelection).pipe(
    switchMap(selection => selection ? this.http.get<PrimaryCohort>(this.url + '/cohort', {
      params: { schoolYearId: selection.schoolYearId, gradeLevel: selection.gradeLevel }, context: this.context(),
    }).pipe(
      map(data => ({ state: 'ready', data }) as const),
      startWith<LoadState<PrimaryCohort>>({ state: 'loading' }),
      catchError(() => of<LoadState<PrimaryCohort>>({ state: 'error' })),
    ) : of<LoadState<PrimaryCohort>>({ state: 'idle' })),
  ), { initialValue: { state: 'idle' } as LoadState<PrimaryCohort> });

  readonly summary = toSignal(toObservable(this.selection).pipe(
    switchMap(params => params ? this.http.get<Summary>(this.url, { params, context: this.context() }).pipe(
      map(data => ({ state: 'ready', data: this.sortSummary(data) }) as const),
      startWith<LoadState<Summary>>({ state: 'loading' }),
      catchError(() => of<LoadState<Summary>>({ state: 'error' })),
    ) : of<LoadState<Summary>>({ state: 'idle' })),
  ), { initialValue: { state: 'idle' } as LoadState<Summary> });

  t(key: string): string { return this.language.t(key); }

  changeYear(id: string): void {
    this.yearId.set(id);
    this.changeGrade('');
  }

  changeGrade(grade: string): void {
    this.grade.set(grade);
    this.homeroom.set('');
    this.subjectId.set('');
    this.clearResult();
    this.cohortSelection.set(grade ? { schoolYearId: this.yearId(), gradeLevel: grade, attempt: 0 } : null);
  }

  clearResult(): void { this.selection.set(null); }

  retryCohort(): void {
    this.cohortSelection.update(selection => selection && { ...selection, attempt: selection.attempt + 1 });
  }

  load(): void {
    if (this.yearId() && this.grades().includes(this.grade())) {
      this.selection.set({ schoolYearId: this.yearId(), gradeLevel: this.grade(), homeroom: this.homeroom(),
        subjectId: this.subjectId(), includeMarks: this.gradebook(), includeWarnings: this.includeWarnings() });
    }
  }

  retryCatalog(): void { this.catalogAttempt.update(value => value + 1); }

  period(item: Pick<GradebookItem, 'periodName' | 'semester' | 'stage'>): string {
    if (item.periodName) return item.periodName;
    const label = (value: string) => {
      const key = 'sis.period.' + value;
      const text = this.t(key);
      return text === key ? value : text;
    };
    const semester = label(item.semester);
    return item.semester === 'BEGIN' || item.semester === 'FULL_YEAR' ? semester : semester + ' · ' + label(item.stage);
  }

  async exportExcel(): Promise<void> {
    const result = this.summary();
    if (result.state !== 'ready' || this.exporting()) return;
    this.exporting.set(true);
    const title = this.t(this.gradebook() ? 'sis.primaryGradebook' : 'sis.summaryTitle');
    const year = this.catalog();
    const period = year.state === 'ready' ? year.data.find(item => item.id === this.yearId())?.name : undefined;
    const columns = [
      'sis.subject', 'transcript.term', 'sis.item', 'reports.table.student', 'reports.table.class',
      'sis.summaryStudents', 'sis.result', 'sis.summaryRatings', 'sis.comment',
    ];
    const marks = result.data.marks?.map(({ student, mark }) => [
      mark.subject, this.period(mark), mark.gradeItem, student.fullName, student.homeroom, null,
      mark.score !== null && mark.maxScore !== null ? mark.score + ' / ' + mark.maxScore : mark.score ?? mark.letter,
      null, mark.comment,
    ]);
    const summary = result.data.subjects.flatMap(subject => subject.items.map(item => [
      subject.name, this.period(item), item.item, null, null, item.students,
      item.average !== null && item.maxScore !== null ? item.average + ' / ' + item.maxScore : item.average,
      item.ratings.map(rating => rating.letter + ' (' + rating.count + ')').join(', '), null,
    ]));
    const warnings = (result.data.warnings ?? []).map(row => [
      this.t('sis.warningTitle'), null, null, row.student.fullName, row.student.homeroom, null,
      this.t('support.status.' + row.status), this.t('support.progress.' + row.progress), null,
    ]);
    try {
      await this.excel.download<ReportExportCell[]>({ fileName: title + '-' + (period ?? this.yearId()), title, period,
        filters: [[this.t('transcript.grade'), this.grade()], [this.t('reports.table.class'), this.homeroom() || '—']],
        columns: columns.map((key, index) => ({ header: this.t(key), value: row => row[index] })),
        rows: marks ?? [...summary, ...warnings],
      });
    } catch { this.toast.error(this.t('reports.exportError')); }
    finally { this.exporting.set(false); }
  }

  private context(): HttpContext { return new HttpContext().set(SKIP_GLOBAL_API_LOADING, true); }

  private sortSummary(summary: Summary): Summary {
    const locale = this.language.language();
    const rank = (options: string[], value: string) => options.includes(value) ? options.indexOf(value) : options.length;
    summary.subjects.sort((a, b) => a.name.localeCompare(b.name, locale));
    for (const subject of summary.subjects) {
      subject.items.sort((a, b) => rank(semesters, a.semester) - rank(semesters, b.semester) ||
        rank(stages, a.stage) - rank(stages, b.stage) || a.item.localeCompare(b.item, locale) ||
        (a.maxScore ?? 0) - (b.maxScore ?? 0));
    }
    return summary;
  }
}
