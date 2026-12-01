import { HttpClient } from '@angular/common/http';
import { Component, effect, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { BASE_PATH } from '../api/variables';
import { LanguageService } from '../core/language/language.service';

interface Survey { id: number; surveyDate: string; title: string; results: string; recommendations: string | null; recordedByName: string }
interface SurveyPage { items: Survey[]; totalCount: number; page: number; pageSize: number }

@Component({
  selector: 'app-student-health-surveys',
  imports: [FormsModule],
  template: `
    <section class="rounded-xl border border-[#e5dce9] bg-white p-5 sm:p-6">
      <div class="flex flex-wrap items-start justify-between gap-3">
        <div><h3 class="text-lg font-semibold text-[#32124f]">{{ l('Khảo sát sức khỏe', 'Health surveys') }}</h3>
          <p class="mt-1 text-sm text-[#6f6877]">{{ l('Kết quả khảo sát do phòng Y tế nhập vào hồ sơ học sinh.', 'Survey results entered by the health team in the student profile.') }}</p></div>
        <button class="rounded-md bg-[#32124f] px-4 py-2 text-sm font-semibold text-white" (click)="start()">{{ l('Thêm kết quả', 'Add results') }}</button>
      </div>
      @if (error()) { <p role="alert" class="mt-4 text-sm text-red-700">{{ error() }} <button class="underline" (click)="load(page())">{{ l('Thử lại', 'Retry') }}</button></p> }
      @if (editing()) {
        <form class="mt-5 grid gap-4 rounded-lg bg-[#faf7fc] p-4" (ngSubmit)="save()">
          <label class="grid gap-1 text-sm">{{ l('Ngày khảo sát', 'Survey date') }}<input type="date" class="rounded-md border bg-white p-2" name="surveyDate" [(ngModel)]="form.surveyDate" required /></label>
          <label class="grid gap-1 text-sm">{{ l('Tên khảo sát / đợt khảo sát', 'Survey title / round') }}<input class="rounded-md border bg-white p-2" name="title" [(ngModel)]="form.title" required maxlength="255" /></label>
          <label class="grid gap-1 text-sm">{{ l('Kết quả khảo sát', 'Survey results') }}<textarea class="rounded-md border bg-white p-2" rows="5" name="results" [(ngModel)]="form.results" required maxlength="10000"></textarea></label>
          <label class="grid gap-1 text-sm">{{ l('Khuyến nghị / theo dõi', 'Recommendations / follow-up') }}<textarea class="rounded-md border bg-white p-2" rows="3" name="recommendations" [(ngModel)]="form.recommendations" maxlength="5000"></textarea></label>
          <div class="flex gap-2"><button type="submit" [disabled]="saving()" class="rounded-md bg-[#32124f] px-4 py-2 text-sm text-white disabled:opacity-50">{{ l('Lưu', 'Save') }}</button>
            <button type="button" [disabled]="saving()" class="rounded-md border px-4 py-2 text-sm" (click)="editing.set(false)">{{ l('Hủy', 'Cancel') }}</button></div>
        </form>
      }
      @if (loading()) { <p role="status" class="mt-5 text-sm">{{ l('Đang tải…', 'Loading…') }}</p> }
      @for (survey of items(); track survey.id) {
        <article class="mt-5 border-t border-[#eee8f1] pt-4">
          <div class="flex justify-between gap-3"><div><h4 class="font-semibold text-[#32124f]">{{ survey.title }}</h4>
            <p class="mt-1 text-xs text-[#817589]">{{ survey.surveyDate.slice(0, 10) }} · {{ survey.recordedByName }}</p></div>
            <button class="text-sm font-semibold text-[#66358b]" [disabled]="saving()" (click)="start(survey)">{{ l('Sửa', 'Edit') }}</button></div>
          <p class="mt-3 whitespace-pre-wrap break-words text-sm text-[#594f61]">{{ survey.results }}</p>
          @if (survey.recommendations) { <p class="mt-3 whitespace-pre-wrap break-words text-sm"><strong>{{ l('Khuyến nghị:', 'Recommendations:') }}</strong> {{ survey.recommendations }}</p> }
        </article>
      } @empty { @if (!loading() && !error()) { <p class="mt-5 text-sm text-[#817589]">{{ l('Chưa có kết quả khảo sát.', 'No survey results yet.') }}</p> } }
      @if (total() > 10) { <div class="mt-5 flex items-center justify-between text-sm"><button [disabled]="page() <= 1 || loading()" (click)="load(page() - 1)">{{ l('Trước', 'Previous') }}</button><span>{{ page() }} / {{ pages() }}</span><button [disabled]="page() >= pages() || loading()" (click)="load(page() + 1)">{{ l('Sau', 'Next') }}</button></div> }
    </section>
  `,
})
export class StudentHealthSurveysComponent {
  readonly studentId = input.required<number>();
  private readonly http = inject(HttpClient);
  private readonly base = inject(BASE_PATH);
  private readonly language = inject(LanguageService);
  readonly items = signal<Survey[]>([]);
  readonly page = signal(1); readonly total = signal(0);
  readonly editing = signal(false); readonly saving = signal(false); readonly loading = signal(false);
  readonly error = signal('');
  private editId: number | null = null;
  private generation = 0;
  form = { surveyDate: '', title: '', results: '', recommendations: '' };
  constructor() { effect(() => { this.studentId(); this.items.set([]); this.total.set(0); this.page.set(1); this.editing.set(false); this.load(1); }); }
  l(vi: string, en: string): string { return this.language.language() === 'vi' ? vi : en; }
  pages(): number { return Math.max(1, Math.ceil(this.total() / 10)); }
  load(page: number): void {
    const generation = ++this.generation;
    this.loading.set(true); this.error.set('');
    this.http.get<SurveyPage>(`${this.base}/api/students/${this.studentId()}/health-surveys`, { params: { page } }).subscribe({
      next: result => { if (generation !== this.generation) return; this.items.set(result.items); this.total.set(result.totalCount); this.page.set(result.page); this.loading.set(false); },
      error: () => { if (generation === this.generation) { this.loading.set(false); this.error.set(this.l('Không tải được khảo sát.', 'Unable to load surveys.')); } },
    });
  }
  start(survey?: Survey): void {
    this.editId = survey?.id ?? null;
    const today = new Date();
    const date = `${today.getFullYear()}-${String(today.getMonth() + 1).padStart(2, '0')}-${String(today.getDate()).padStart(2, '0')}`;
    this.form = { surveyDate: survey?.surveyDate.slice(0, 10) ?? date, title: survey?.title ?? '', results: survey?.results ?? '', recommendations: survey?.recommendations ?? '' };
    this.editing.set(true); this.error.set('');
  }
  save(): void {
    if (this.saving() || !this.form.title.trim() || !this.form.results.trim() || !this.form.surveyDate) return;
    const studentId = this.studentId();
    this.saving.set(true); this.error.set('');
    const url = `${this.base}/api/students/${studentId}/health-surveys`;
    const request = this.editId === null ? this.http.post(url, this.form) : this.http.put(`${url}/${this.editId}`, this.form);
    request.subscribe({ next: () => { this.saving.set(false); if (studentId === this.studentId()) { this.editing.set(false); this.load(1); } },
      error: () => { this.saving.set(false); if (studentId === this.studentId()) this.error.set(this.l('Không lưu được kết quả. Vui lòng thử lại.', 'Unable to save results. Please retry.')); } });
  }
}
