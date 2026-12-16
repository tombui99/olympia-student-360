import { reportEvidence, StandardAiEvidence, summaryEvidence } from './ai-report-evidence';
import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, computed, inject, Input, OnChanges, signal } from '@angular/core';
import { BASE_PATH } from '../api/variables';
import { LanguageService } from '../core/language/language.service';
import { ToastService } from '../core/toast/toast.service';
import { SisBusLogComponent } from '../students/sis-bus-log.component';
import { activityDateRange, activityPeriodExportFilters, ActivityPeriodSelection } from './activity-period';
import { ReportExcelExportService } from './report-excel-export.service';
import { ReportExportButtonComponent } from './report-export-button.component';

interface BusDistribution { label: string | null; code: string | null; trips: number; students: number }
interface BusSummary {
  totalTrips: number; distinctStudents: number; pickUps: number; dropOffs: number;
  distribution: BusDistribution[]; sourceAvailable: boolean;
}

@Component({
  selector: 'app-bus-report',
  imports: [SisBusLogComponent, ReportExportButtonComponent],
  template: `
    <section class="overflow-hidden rounded-xl border border-[#e7e0eb] bg-white" [attr.aria-busy]="loading()">
      <header class="flex flex-wrap items-start justify-between gap-3 border-b border-[#eee8f1] p-5">
        <div>
          <p class="text-xs font-bold uppercase tracking-widest text-[#8a6811]">{{ periodLabel }}</p>
          <h3 class="mt-2 text-xl font-semibold text-[#32124f]">{{ title() }}</h3>
          <p class="mt-1 text-sm text-[#6f6877]">{{ l('Số chuyến và học sinh đi xe theo nhật ký SchoolOnline SIS.', 'Trips and students from SchoolOnline SIS bus logs.') }}</p>
          <p class="mt-1 text-xs text-[#817589]">{{ l('Mỗi lượt đón hoặc trả được tính là một chuyến. Nhật ký xe không tự tạo vi phạm.', 'Each pick-up or drop-off counts as one trip. Trip logs do not create violations.') }}</p>
        </div>
        <app-report-export-button [exporting]="exporting()" [disabled]="loading() || failed() || !summary()?.totalTrips" (exportRequested)="exportExcel()" />
      </header>
      @if (loading()) {
        <p role="status" class="p-6 text-sm">{{ language.t('reports.loading') }}</p>
      } @else if (failed()) {
        <p role="alert" class="p-6 text-sm text-red-700">{{ language.t('reports.loadError') }}
          <button type="button" class="ml-2 font-semibold underline" (click)="load()">{{ language.t('reports.retry') }}</button>
        </p>
      } @else if (summary(); as result) {
        @if (!result.sourceAvailable) {
          <p class="p-5 text-sm text-amber-800">{{ l('Chưa đồng bộ nhật ký xe bus từ SIS.', 'SIS bus logs have not been synced yet.') }}</p>
        }
        <div class="grid gap-px border-b border-[#eee8f1] bg-[#eee8f1] sm:grid-cols-4">
          @for (card of cards(); track card.label) {
            <div class="bg-white p-5"><p class="text-xs text-[#817589]">{{ card.label }}</p><p class="mt-2 text-3xl font-semibold text-[#32124f]">{{ card.value }}</p></div>
          }
        </div>
        <div class="overflow-auto p-5">
          <table class="w-full text-left text-sm">
            <thead class="bg-[#f5f0f7] text-[#5d486b]"><tr>
              <th class="p-3">{{ dimension === 'route' ? l('Tuyến xe', 'Route') : l('Chiều đi', 'Direction') }}</th>
              <th class="p-3 text-right">{{ l('Số chuyến', 'Trips') }}</th>
              <th class="p-3 text-right">{{ language.t('reports.supplemental.students') }}</th>
              <th class="p-3 text-right">%</th>
            </tr></thead>
            <tbody class="divide-y divide-[#eee8f1]">
              @for (row of result.distribution; track row.code + ':' + row.label) {
                <tr><td class="p-3 font-semibold text-[#32124f]">{{ label(row) }}</td>
                  <td class="p-3 text-right">{{ row.trips }}</td><td class="p-3 text-right">{{ row.students }}</td>
                  <td class="p-3 text-right">{{ share(row.trips, result.totalTrips) }}%</td></tr>
              } @empty {
                <tr><td colspan="4" class="p-6 text-center text-[#817589]">{{ language.t('reports.noData') }}</td></tr>
              }
            </tbody>
          </table>
        </div>
      }
    </section>
    @if (range(); as dates) { <div class="mt-5"><app-sis-bus-log [dateRange]="dates" /></div> }
  `,
})
export class BusReportComponent implements OnChanges {
  @Input() dimension: 'route' | 'direction' = 'route';
  @Input() academicYear = '';
  @Input() term = 'all';
  @Input() periodLabel = '';
  @Input() activityPeriod: ActivityPeriodSelection | null = null;
  private readonly http = inject(HttpClient);
  private readonly base = inject(BASE_PATH);
  private readonly excel = inject(ReportExcelExportService);
  private readonly toast = inject(ToastService);
  readonly language = inject(LanguageService);
  readonly summary = signal<BusSummary | null>(null);
  readonly range = signal<{ from: string; to: string } | null>(null);
  readonly loading = signal(false);
  readonly failed = signal(false);
  readonly exporting = signal(false);
  private generation = 0;
  readonly cards = computed(() => {
    const result = this.summary();
    return [
      { label: this.l('Số chuyến', 'Trips'), value: result?.totalTrips ?? 0 },
      { label: this.language.t('reports.supplemental.students'), value: result?.distinctStudents ?? 0 },
      { label: this.l('Lượt đón', 'Pick-ups'), value: result?.pickUps ?? 0 },
      { label: this.l('Lượt trả', 'Drop-offs'), value: result?.dropOffs ?? 0 },
    ];
  });

  ngOnChanges(): void { this.load(); }
  l(vi: string, en: string): string { return this.language.language() === 'vi' ? vi : en; }
  title(): string { return this.language.t(this.dimension === 'route' ? 'reports.bus.routes.title' : 'reports.bus.directions.title'); }
  label(row: BusDistribution): string {
    if (this.dimension === 'direction') return row.label === 'pick_up' ? this.l('Đón học sinh', 'Pick-up') : this.l('Trả học sinh', 'Drop-off');
    return [row.code, row.label].filter(Boolean).join(' · ') || '—';
  }
  share(trips: number, total: number): string { return total ? (trips * 100 / total).toFixed(1) : '0.0'; }

  load(): void {
    const generation = ++this.generation;
    if (!/^\d{4}-\d{4}$/.test(this.academicYear)) { this.range.set(null); this.summary.set(null); this.loading.set(false); return; }
    const dates = activityDateRange(this.academicYear, this.term, this.activityPeriod ?? { month: null, weekStart: null });
    this.range.set(dates);
    this.summary.set(null);
    this.failed.set(false);
    if (dates.from > dates.to) {
      this.summary.set({ totalTrips: 0, distinctStudents: 0, pickUps: 0, dropOffs: 0, distribution: [], sourceAvailable: true });
      this.loading.set(false);
      this.range.set(null);
      return;
    }
    this.loading.set(true);
    const params = new HttpParams().set('from', dates.from).set('to', dates.to).set('dimension', this.dimension);
    this.http.get<BusSummary>(`${this.base}/api/sis-bus-attendance/summary`, { params }).subscribe({
      next: result => { if (generation === this.generation) { this.summary.set(result); this.loading.set(false); } },
      error: () => { if (generation === this.generation) { this.failed.set(true); this.loading.set(false); } },
    });
  }

  aiReportEvidence(): StandardAiEvidence | null {
    const data = this.summary();
    if (this.loading() || this.failed() || !data?.sourceAvailable || !data.totalTrips) return null;
    return { charts: [
      summaryEvidence('bus-summary', this.language.t('reports.aiReport.summary'),
        this.cards().map(card => [card.label, card.value])),
      reportEvidence('bus-distribution', this.title(), data.distribution, row => this.label(row), [
        [this.l('Số chuyến', 'Trips'), row => row.trips],
        [this.language.t('reports.supplemental.students'), row => row.students],
      ]),
    ] };
  }

  async exportExcel(): Promise<void> {
    const result = this.summary();
    if (!result?.totalTrips || this.loading() || this.failed() || this.exporting()) return;
    const title = this.title();
    const rows = result.distribution.map(row => ({ ...row, displayLabel: this.label(row) }));
    this.exporting.set(true);
    try {
      await this.excel.download({
        fileName: `${title}-${this.academicYear}-${this.term}`, title, period: this.periodLabel,
        filters: [
          ['Source', 'SchoolOnline SIS'],
          ...activityPeriodExportFilters(this.academicYear, this.activityPeriod, key => this.language.t(key)),
          ...this.cards().map(card => [card.label, String(card.value)] as [string, string]),
        ],
        columns: [
          { header: this.dimension === 'route' ? this.l('Tuyến xe', 'Route') : this.l('Chiều đi', 'Direction'), value: row => row.displayLabel },
          { header: this.l('Số chuyến', 'Trips'), value: row => row.trips },
          { header: this.language.t('reports.supplemental.students'), value: row => row.students },
          { header: '%', value: row => Number(this.share(row.trips, result.totalTrips)) },
        ], rows,
      });
    } catch { this.toast.error(this.language.t('reports.exportError')); }
    finally { this.exporting.set(false); }
  }
}
