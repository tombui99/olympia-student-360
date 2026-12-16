import { DecimalPipe } from '@angular/common';
import { HttpClient } from '@angular/common/http';
import { Component, computed, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { catchError, map, of, startWith, switchMap } from 'rxjs';
import { BASE_PATH } from '../api/variables';
import { LanguageService } from '../core/language/language.service';
import { ToastService } from '../core/toast/toast.service';
import { ActivityPeriodSelection } from './activity-period';
import { ReportExcelExportService } from './report-excel-export.service';
import { ReportExportButtonComponent } from './report-export-button.component';

export type SchoolIndicator = 'discipline-monthly' | 'safety-by-grade' | 'injury-by-class' | 'mental-goals';
interface IndicatorRow { year: number; month: number; group: string | null; count: number; total: number; pending: number }
interface IndicatorSection { key: string; rows: IndicatorRow[] }
type View = { state: 'ready'; sections: IndicatorSection[] } | { state: 'loading' | 'error' };

@Component({
  selector: 'app-school-indicator-report',
  imports: [DecimalPipe, ReportExportButtonComponent],
  template: `
    <section class="space-y-5 rounded-xl border border-[#e7e0eb] bg-white p-5">
      <header class="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h3 class="text-xl font-semibold text-[#32124f]">{{ label('title') }}</h3>
          <p class="mt-1 text-sm text-[#65596d]">{{ label('method') }}</p>
        </div>
        <app-report-export-button [exporting]="exporting()" [disabled]="!rows().length" (exportRequested)="exportExcel()" />
      </header>
      @let result = view();
      @if (result.state === 'loading') { <p role="status">{{ t('reports.loading') }}</p> }
      @else if (result.state === 'error') {
        <p role="alert">{{ t('reports.loadError') }}
          <button type="button" class="font-semibold underline" (click)="retry()">{{ t('reports.retry') }}</button>
        </p>
      } @else if (result.state === 'ready') {
        @for (section of result.sections; track section.key) {
          <div class="overflow-x-auto">
            <table class="w-full min-w-[35rem] text-left text-sm">
              <caption class="mb-2 text-left font-semibold text-[#32124f]">{{ t('reports.indicator.section.' + section.key) }}</caption>
              <thead class="bg-[#f5f0f7]"><tr>
                <th scope="col" class="p-3">{{ t('reports.learningReview.month') }}</th>
                @if (!mental()) { <th scope="col" class="p-3">{{ t('reports.indicator.group.' + section.key) }}</th> }
                <th scope="col" class="p-3 text-right">{{ label('count') }}</th>
                <th scope="col" class="p-3 text-right">{{ label('total') }}</th>
                <th scope="col" class="p-3 text-right">{{ t('reports.learningReview.rate') }}</th>
                @if (mental()) {
                  <th scope="col" class="p-3 text-right">{{ t('reports.indicator.notAchieved') }}</th>
                  <th scope="col" class="p-3 text-right">{{ t('reports.indicator.pending') }}</th>
                }
              </tr></thead>
              <tbody class="divide-y divide-[#eee8f1]">
                @for (row of section.rows; track $index) {
                  <tr><td class="p-3">{{ period(row) }}</td>
                    @if (!mental()) { <td class="p-3">{{ row.group ?? '—' }}</td> }
                    <td class="p-3 text-right">{{ row.count }}</td><td class="p-3 text-right">{{ row.total }}</td>
                    <td class="p-3 text-right">@if (row.total) { {{ rate(row) | number:'1.0-1' }}% } @else { — }</td>
                    @if (mental()) {
                      <td class="p-3 text-right">{{ row.total - row.count }} @if (row.total) { ({{ 100 - rate(row) | number:'1.0-1' }}%) }</td>
                      <td class="p-3 text-right">{{ row.pending }}</td>
                    }
                  </tr>
                } @empty { <tr><td [attr.colspan]="mental() ? 6 : 5" class="p-4 text-center">{{ t('reports.noData') }}</td></tr> }
              </tbody>
            </table>
          </div>
        }
      }
    </section>
  `,
})
export class SchoolIndicatorReportComponent {
  private readonly http = inject(HttpClient);
  private readonly language = inject(LanguageService);
  private readonly excel = inject(ReportExcelExportService);
  private readonly toast = inject(ToastService);
  private readonly base = inject(BASE_PATH) + '/api/reports/school-indicators';
  readonly report = input.required<SchoolIndicator>();
  readonly academicYear = input.required<string>();
  readonly term = input.required<string>();
  readonly activity = input.required<ActivityPeriodSelection>();
  readonly periodLabel = input.required<string>();
  readonly mental = computed(() => this.report() === 'mental-goals');
  readonly exporting = signal(false);
  private readonly attempt = signal(0);
  private readonly query = computed(() => {
    const { month, weekStart } = this.activity();
    return { report: this.report(), academicYear: this.academicYear(), term: this.term(), month, weekStart, attempt: this.attempt() };
  });
  readonly view = toSignal(toObservable(this.query).pipe(switchMap(query => {
    const params = { academicYear: query.academicYear, term: query.term,
      ...(query.month !== null ? { month: query.month } : {}), ...(query.weekStart ? { weekStart: query.weekStart } : {}) };
    if (!params.academicYear) return of<View>({ state: 'loading' });
    return this.http.get<IndicatorSection[]>(`${this.base}/${query.report}`, { params }).pipe(
      map(sections => ({ state: 'ready', sections }) as const),
      startWith<View>({ state: 'loading' }),
      catchError(() => of<View>({ state: 'error' })),
    );
  })), { initialValue: { state: 'loading' } as View });
  readonly rows = computed(() => {
    const view = this.view();
    return view.state === 'ready' ? view.sections.flatMap(section => section.rows.map(row => ({ ...row, key: section.key }))) : [];
  });

  retry(): void { this.attempt.update(value => value + 1); }
  t(key: string): string { return this.language.t(key); }
  label(suffix: string): string { return this.t('reports.indicator.' + this.report() + '.' + suffix); }
  period(row: IndicatorRow): string { return `${String(row.month).padStart(2, '0')}/${row.year}`; }
  rate(row: IndicatorRow): number { return row.total ? row.count / row.total * 100 : 0; }

  async exportExcel(): Promise<void> {
    if (this.exporting() || !this.rows().length) return;
    this.exporting.set(true);
    const title = this.label('title');
    try {
      await this.excel.download({ fileName: title + '-' + this.academicYear(), title, period: this.periodLabel(),
        rows: this.rows(),
        filters: [[this.t('reports.learningReview.month'), this.activity().month], [this.t('reports.activityPeriod.week'), this.activity().weekStart]],
        columns: [
          { header: title, value: row => this.t('reports.indicator.section.' + row.key) },
          { header: this.t('reports.learningReview.month'), value: row => this.period(row) },
          { header: this.t('reports.indicator.group'), value: row => row.group },
          { header: this.label('count'), value: row => row.count },
          { header: this.label('total'), value: row => row.total },
          { header: this.t('reports.learningReview.rate'), value: row => row.total ? this.rate(row) : null, format: 'percentage' },
          ...(this.mental() ? [
            { header: this.t('reports.indicator.notAchieved'), value: (row: IndicatorRow) => row.total - row.count },
            { header: this.t('reports.indicator.pending'), value: (row: IndicatorRow) => row.pending },
          ] : []),
        ],
      });
    } catch { this.toast.error(this.t('reports.exportError')); }
    finally { this.exporting.set(false); }
  }
}
