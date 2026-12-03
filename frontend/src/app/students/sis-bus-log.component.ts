import { HttpClient, HttpParams } from '@angular/common/http';
import { Component, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { BASE_PATH } from '../api/variables';
import { LanguageService } from '../core/language/language.service';

interface Trip { routeCode: string | null; routeName: string | null; defaultTime: string | null; boardedAt: string | null; alightedAt: string | null; monitor: string | null; note: string | null }
interface Log { id: string; studentId: number; name: string; homeroom: string | null; date: string; pickUp: Trip | null; dropOff: Trip | null }
interface Page { items: Log[]; totalCount: number; page: number; pageSize: number; sourceAvailable: boolean }
const localDate = (date: Date) => `${date.getFullYear()}-${String(date.getMonth()+1).padStart(2, '0')}-${String(date.getDate()).padStart(2, '0')}`;

@Component({
  selector: 'app-sis-bus-log', imports: [FormsModule, RouterLink],
  template: `
    <section class="overflow-hidden rounded-xl border border-[#e5dce9] bg-white">
      <header class="p-5"><h3 class="text-xl font-semibold text-[#32124f]">{{ l('Nhật ký xe bus · SIS', 'Bus trip log · SIS') }}</h3>
        <p class="mt-2 text-sm text-[#6f6877]">{{ l('Nhật ký lên, xuống xe và ghi chú giám sát viên từ SchoolOnline.', 'Boarding, alighting and monitor notes from SchoolOnline.') }}</p></header>
      <form class="flex flex-wrap items-end gap-3 border-y bg-[#faf7fc] p-5" (ngSubmit)="load(1)">
        @if (!dateRange()) {
          <label class="grid gap-1 text-sm">{{ l('Từ ngày', 'From') }}<input class="rounded-md border bg-white p-2" type="date" name="from" [(ngModel)]="from" required /></label>
          <label class="grid gap-1 text-sm">{{ l('Đến ngày', 'To') }}<input class="rounded-md border bg-white p-2" type="date" name="to" [(ngModel)]="to" required /></label>
        } @else { <p class="py-2 text-sm text-[#6f6877]">{{ from }} – {{ to }}</p> }
        @if (!studentId()) { <label class="grid gap-1 text-sm">{{ l('Học sinh / lớp', 'Student / class') }}<input class="rounded-md border bg-white p-2" name="search" [(ngModel)]="search" maxlength="100" /></label> }
        <button class="rounded-md bg-[#32124f] px-4 py-2 text-sm text-white disabled:opacity-50" [disabled]="loading()">{{ l('Xem nhật ký', 'View log') }}</button>
      </form>
      @if (error()) { <p role="alert" class="p-5 text-sm text-red-700">{{ error() }}</p> }
      @if (loading()) { <p role="status" class="p-5 text-sm">{{ l('Đang tải…', 'Loading…') }}</p> }
      @if (data(); as result) {
        @if (!result.sourceAvailable) { <p class="p-5 text-sm text-amber-800">{{ l('Chưa đồng bộ nhật ký xe bus từ SIS.', 'SIS bus logs have not been synced yet.') }}</p> }
        <div class="overflow-auto"><table class="w-full min-w-[1100px] text-left text-sm">
          <thead class="bg-[#f5f0f8] text-[#65596d]"><tr>
            @for (heading of headings(); track heading) { <th class="px-4 py-3 font-semibold">{{ heading }}</th> }
          </tr></thead><tbody class="divide-y divide-[#eee8f1]">
            @for (log of result.items; track log.id) {
              @for (trip of trips(log); track trip.direction) {
                <tr><td class="whitespace-nowrap px-4 py-3">{{ log.date }}</td>
                  <td class="px-4 py-3"><a class="font-semibold text-[#66358b]" [routerLink]="['/students', log.studentId]" [queryParams]="{ section: 'transport' }">{{ log.name }}</a><span class="block text-xs text-[#817589]">{{ log.homeroom || '—' }}</span></td>
                  <td class="whitespace-nowrap px-4 py-3">{{ trip.direction }}</td><td class="px-4 py-3">{{ trip.value.routeCode || '—' }}<span class="block text-xs">{{ trip.value.routeName }}</span></td>
                  <td class="px-4 py-3">{{ trip.value.defaultTime || '—' }}</td><td class="whitespace-nowrap px-4 py-3">{{ time(trip.value.boardedAt) }}</td><td class="whitespace-nowrap px-4 py-3">{{ time(trip.value.alightedAt) }}</td>
                  <td class="px-4 py-3">{{ trip.value.monitor || '—' }}</td><td class="max-w-md whitespace-pre-wrap break-words px-4 py-3">{{ trip.value.note || '—' }}</td></tr>
              }
            } @empty { <tr><td colspan="9" class="p-6 text-center text-[#817589]">{{ l('Không có nhật ký trong khoảng ngày đã chọn.', 'No trip logs for the selected dates.') }}</td></tr> }
          </tbody></table></div>
        <div class="flex items-center justify-between border-t p-5 text-sm"><button [disabled]="result.page <= 1 || loading()" (click)="load(result.page - 1)">{{ l('Trước', 'Previous') }}</button><span>{{ result.totalCount }} {{ l('nhật ký', 'logs') }} · {{ result.page }} / {{ pages(result) }}</span><button [disabled]="result.page >= pages(result) || loading()" (click)="load(result.page + 1)">{{ l('Sau', 'Next') }}</button></div>
      }
    </section>
  `,
})
export class SisBusLogComponent {
  readonly studentId = input<number | null>(null);
  readonly dateRange = input<{ from: string; to: string } | null>(null);
  private readonly http = inject(HttpClient); private readonly base = inject(BASE_PATH); private readonly language = inject(LanguageService);
  readonly data = signal<Page | null>(null); readonly loading = signal(false); readonly error = signal('');
  from = localDate(new Date(Date.now() - 30*86400000)); to = localDate(new Date()); search = '';
  private generation = 0;
  constructor() { effect(() => {
    this.studentId();
    const range = this.dateRange();
    if (range) { this.from = range.from; this.to = range.to; }
    this.data.set(null); this.load(1);
  }); }
  l(vi: string, en: string): string { return this.language.language() === 'vi' ? vi : en; }
  headings(): string[] { return [this.l('Ngày', 'Date'), this.l('Học sinh', 'Student'), this.l('Chiều', 'Direction'), this.l('Tuyến', 'Route'), this.l('Giờ dự kiến', 'Expected time'), this.l('Lên xe', 'Boarded'), this.l('Xuống xe', 'Alighted'), this.l('Giám sát viên', 'Monitor'), this.l('Ghi chú', 'Notes')]; }
  trips(log: Log): { direction: string; value: Trip }[] {
    const values = [{ direction: this.l('Chiều đi', 'Pick-up'), value: log.pickUp }, { direction: this.l('Chiều về', 'Drop-off'), value: log.dropOff }];
    const trips = values.filter((entry): entry is {direction: string; value: Trip} => entry.value !== null);
    return trips.length ? trips : [{direction: '—', value: {routeCode: null, routeName: null, defaultTime: null, boardedAt: null, alightedAt: null, monitor: null, note: null}}];
  }
  time(value: string | null): string { if (!value) return '—'; const date = new Date(value); return isNaN(date.getTime()) ? value : date.toLocaleString(this.language.language() === 'vi' ? 'vi-VN' : 'en-GB', { timeZone: 'Asia/Ho_Chi_Minh' }); }
  pages(page: Page): number { return Math.max(1, Math.ceil(page.totalCount / page.pageSize)); }
  load(page: number): void {
    if (!this.from || !this.to || this.from > this.to) { this.error.set(this.l('Vui lòng chọn khoảng ngày hợp lệ.', 'Choose a valid date range.')); return; }
    const generation = ++this.generation;
    let params = new HttpParams().set('from', this.from).set('to', this.to).set('page', page).set('search', this.search);
    if (this.studentId() !== null) params = params.set('studentId', this.studentId()!);
    this.loading.set(true); this.error.set('');
    this.http.get<Page>(`${this.base}/api/sis-bus-attendance`, { params }).subscribe({
      next: result => { if (generation === this.generation) { this.data.set(result); this.loading.set(false); } },
      error: () => { if (generation === this.generation) { this.data.set(null); this.loading.set(false); this.error.set(this.l('Không tải được nhật ký xe bus.', 'Unable to load bus logs.')); } },
    });
  }
}
