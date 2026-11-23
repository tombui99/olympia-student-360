import { AfterViewInit, Component, DestroyRef, ElementRef, EventEmitter, Input, Output, inject, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import type { HttpErrorResponse } from '@angular/common/http';
import { LanguageService } from '../core/language/language.service';
import { SchoolTranscript, TranscriptsService } from './transcripts.service';
import type { IbImportPreview } from './ib-transcript-excel';

@Component({
  selector: 'app-ib-transcript-import',
  template: `
    <dialog #dialog class="no-print m-auto max-h-[90vh] w-[calc(100%_-_2rem)] max-w-6xl overflow-hidden rounded-2xl border border-[#d8cede] bg-white p-0 text-[#32124f] shadow-2xl backdrop:bg-[#241331]/50"
      aria-labelledby="ib-import-title" aria-describedby="ib-import-description" (cancel)="cancel($event)">
      <div class="flex max-h-[90vh] flex-col">
        <header class="flex items-start justify-between gap-4 border-b border-[#e8e1eb] px-6 py-5">
          <div>
            <h2 id="ib-import-title" class="text-xl font-semibold">{{ t('transcript.import.title') }}</h2>
            <p class="mt-1 text-sm font-semibold text-[#6d3a91]">{{ source.studentName }} · {{ source.sisUserId }}</p>
            <p id="ib-import-description" class="mt-2 text-sm text-[#706477]">{{ t('transcript.import.description') }}</p>
          </div>
          <button type="button" class="rounded-lg px-3 py-1 text-2xl disabled:opacity-40" [disabled]="busy()" [attr.aria-label]="t('transcript.import.close')" (click)="dismiss()">×</button>
        </header>
        <div class="space-y-5 overflow-y-auto px-6 py-5" [attr.aria-busy]="busy()">
          <div class="grid gap-4 md:grid-cols-2">
            <section class="rounded-xl border border-[#ded6e3] p-4">
              <h3 class="font-semibold">1. {{ t('transcript.import.download') }}</h3>
              <p class="mt-2 text-sm leading-6 text-[#706477]">{{ t('transcript.import.downloadHelp') }}</p>
              <button type="button" autofocus class="mt-3 rounded-lg border border-[#d8cede] px-4 py-2.5 text-sm font-semibold disabled:opacity-50" [disabled]="busy()" (click)="downloadTemplate()">{{ t(downloading() ? 'transcript.import.downloading' : 'transcript.import.download') }}</button>
            </section>
            <section class="rounded-xl border border-[#ded6e3] p-4">
              <h3 class="font-semibold">2. {{ t('transcript.import.upload') }}</h3>
              <p class="mt-2 text-sm leading-6 text-[#706477]">{{ t('transcript.import.uploadHelp') }}</p>
              <input #fileInput id="ib-import-file" type="file" hidden accept=".xlsx,application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"
                [disabled]="busy() || needsReload()" (change)="selectFile($event)" />
              <button type="button" class="mt-3 rounded-lg border border-[#d8cede] px-4 py-2.5 text-sm font-semibold disabled:opacity-50"
                [disabled]="busy() || needsReload()" (click)="fileInput.click()">{{ t('transcript.import.chooseFile') }}</button>
              @if (fileName()) { <p class="mt-2 break-all text-sm text-[#706477]">{{ fileName() }}</p> }
            </section>
          </div>
          <p class="rounded-lg bg-[#faf7ec] p-3 text-sm leading-6 text-[#6e5519]">{{ t('transcript.import.updateHelp') }} {{ t('transcript.import.blankHelp') }}</p>
          @if (parsing()) { <p role="status" class="text-sm font-semibold">{{ t('transcript.import.validating') }}</p> }
          @if (error()) { <p role="alert" class="whitespace-pre-line break-words rounded-lg bg-red-50 p-3 text-sm text-[#8b2727]">{{ error() }}</p> }
          @if (preview(); as result) {
            <section aria-live="polite">
              <h3 class="font-semibold">3. {{ t('transcript.import.review') }}</h3>
              @if (result.issues.length) {
                <div role="alert" class="mt-3 rounded-lg border border-red-200 bg-red-50 p-4 text-sm text-[#8b2727]">
                  <p class="font-semibold">{{ t('transcript.import.blocked').replace('{count}', '' + result.issues.length) }}</p>
                  <ul class="mt-2 max-h-52 list-disc space-y-1 overflow-y-auto pl-5">
                    @for (issue of result.issues.slice(0, 100); track $index) {
                      <li><strong>{{ issue.cell }}</strong> {{ t(issue.key) }}</li>
                    }
                  </ul>
                  @if (result.issues.length > 100) { <p class="mt-2">{{ t('transcript.import.moreErrors') }}</p> }
                </div>
              } @else if (!error()) {
                <p role="status" class="mt-3 rounded-lg bg-green-50 p-3 text-sm font-semibold text-green-800">{{ t('transcript.import.valid').replace('{count}', '' + result.rows.length) }}</p>
              }
              @if (result.rows.length) {
                <p class="mt-4 text-sm text-[#706477]">{{ t('transcript.import.previewHelp') }}</p>
                <div class="mt-2 max-h-72 overflow-auto rounded-lg border border-[#ded6e3]">
                  <table class="w-full min-w-[960px] text-left text-sm">
                    <thead class="sticky top-0 bg-[#f1eaf4]"><tr>
                      <th class="p-2">{{ t('transcript.import.row') }}</th><th class="p-2">{{ t('transcript.academicYearFilter') }}</th><th class="p-2">{{ t('transcript.grade') }}</th>
                      <th class="p-2">{{ t('transcript.subject') }}</th><th class="p-2">HL/SL</th><th class="p-2">{{ t('transcript.editor.predicted') }}</th>
                      <th class="p-2">Term 1</th><th class="p-2">Term 2</th><th class="p-2">Term 3</th><th class="p-2">Term 4</th>
                    </tr></thead>
                    <tbody>@for (row of result.rows; track row.row) {
                      <tr class="border-t border-[#e8e1eb]">
                        <td class="p-2">{{ row.row }}</td><td class="p-2">{{ row.academicYear }}</td><td class="p-2">{{ row.gradeLevel }}</td>
                        <td class="p-2"><span class="block font-semibold">{{ row.subjectName }}</span><span class="text-xs text-[#706477]">{{ row.subjectCode }}</span></td>
                        <td class="p-2">{{ row.level || '—' }}</td><td class="p-2">{{ row.predictedGrade || '—' }}</td>
                        <td class="p-2">{{ row.term1 || '—' }}</td><td class="p-2">{{ row.term2 || '—' }}</td><td class="p-2">{{ row.term3 || '—' }}</td><td class="p-2">{{ row.term4 || '—' }}</td>
                      </tr>
                    }</tbody>
                  </table>
                </div>
              }
            </section>
          }
        </div>
        <footer class="flex flex-wrap justify-end gap-3 border-t border-[#e8e1eb] bg-[#faf8fb] px-6 py-4">
          <button type="button" class="rounded-lg border border-[#d8cede] px-4 py-2.5 text-sm font-semibold disabled:opacity-50" [disabled]="busy()" (click)="dismiss()">{{ t('workspace.cancel') }}</button>
          <button type="button" class="rounded-lg bg-[#32124f] px-4 py-2.5 text-sm font-semibold text-white disabled:opacity-40" [disabled]="busy() || !preview()?.record || needsReload()" (click)="save()">{{ t(saving() ? 'transcript.editor.saving' : 'transcript.import.save') }}</button>
        </footer>
      </div>
    </dialog>
  `,
})
export class IbTranscriptImportComponent implements AfterViewInit {
  @Input({ required: true }) source!: SchoolTranscript;
  @Output() readonly closed = new EventEmitter<boolean>();
  @Output() readonly imported = new EventEmitter<void>();
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  private readonly language = inject(LanguageService);
  private readonly service = inject(TranscriptsService);
  private readonly destroyRef = inject(DestroyRef);
  readonly preview = signal<IbImportPreview | null>(null);
  readonly error = signal('');
  readonly fileName = signal('');
  readonly downloading = signal(false);
  readonly parsing = signal(false);
  readonly saving = signal(false);
  readonly needsReload = signal(false);

  ngAfterViewInit(): void { this.dialog().nativeElement.showModal(); }
  t(key: string): string { return this.language.t(key); }
  busy(): boolean { return this.downloading() || this.parsing() || this.saving(); }
  cancel(event: Event): void { event.preventDefault(); this.dismiss(); }
  dismiss(): void {
    if (this.busy()) return;
    this.dialog().nativeElement.close();
    this.closed.emit(this.needsReload());
  }

  async downloadTemplate(): Promise<void> {
    if (this.busy()) return;
    this.downloading.set(true); this.error.set('');
    try {
      const { createIbTemplate } = await import('./ib-transcript-excel');
      const buffer = await createIbTemplate(this.source, key => this.t(key)).xlsx.writeBuffer();
      const url = URL.createObjectURL(new Blob([buffer], { type: 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet' }));
      const link = document.createElement('a');
      link.href = url;
      link.download = `IB-transcript-${this.source.studentProfileId}.xlsx`;
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 1000);
    } catch { this.error.set(this.t('transcript.import.downloadError')); }
    finally { this.downloading.set(false); }
  }

  async selectFile(event: Event): Promise<void> {
    const input = event.target as HTMLInputElement, file = input.files?.[0];
    input.value = ''; // Allow retrying the same corrected file.
    if (!file || this.busy() || this.needsReload()) return;
    this.preview.set(null); this.error.set(''); this.fileName.set(file.name);
    if (!/\.xlsx$/i.test(file.name) || !file.size || file.size > 2 * 1024 * 1024) {
      this.error.set(this.t('transcript.import.fileError')); return;
    }
    this.parsing.set(true);
    try {
      const { readIbExcel } = await import('./ib-transcript-excel');
      this.preview.set(await readIbExcel(await file.arrayBuffer(), this.source));
    } catch { this.error.set(this.t('transcript.import.fileError')); }
    finally { this.parsing.set(false); }
  }

  save(): void {
    const record = this.preview()?.record;
    if (!this.source.canEditRecord || !this.source.studentProfileId || !record || this.busy() || this.needsReload()) return;
    this.saving.set(true); this.error.set('');
    this.service.saveRecord(this.source.studentProfileId, record).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => { this.saving.set(false); this.dialog().nativeElement.close(); this.imported.emit(); },
      error: response => {
        this.saving.set(false);
        if (response.status === 409) this.needsReload.set(true);
        this.error.set(this.saveErrorMessage(response));
      },
    });
  }

  private saveErrorMessage(response: HttpErrorResponse): string {
    if (response.status === 409) return this.t('transcript.import.conflict');
    const body = response.error;
    if ((response.status === 400 || response.status === 422) && body && typeof body === 'object' && !Array.isArray(body)) {
      const text = (value: unknown): string => typeof value === 'string' ? value.trim() : '';
      const errors = body.errors ?? body.Errors;
      // ASP.NET model binding returns field errors; transcript rules return a single message.
      const messages: string[] = Array.isArray(errors) ? errors.map(text).filter(Boolean) :
        errors && typeof errors === 'object' ? Object.entries(errors).flatMap(([field, values]) =>
          (Array.isArray(values) ? values : [values]).map(text).filter(Boolean)
            .map(message => field ? `${field}: ${message}` : message)) : [];
      const message = [...new Set(messages)].join('\n') || text(body.message) || text(body.Message) || text(body.detail);
      if (message) return this.t('transcript.import.validationError').replace('{message}', message);
    }
    return this.t('transcript.import.saveError');
  }
}
