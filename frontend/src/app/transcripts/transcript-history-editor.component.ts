import { Component, Input, OnInit, inject } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { LanguageService } from '../core/language/language.service';
import { HISTORICAL_SCALES } from './transcript-historical';
import type { TranscriptYearRecord } from './transcripts.service';

@Component({
  selector: 'app-transcript-history-editor', imports: [FormsModule],
  template: `
    <section class="no-print space-y-4 border-t border-[#ded6e3] bg-[#faf8fb] p-4" aria-labelledby="history-title-{{ year.academicYear }}">
      <div><h3 id="history-title-{{ year.academicYear }}" class="font-semibold text-[#32124f]">{{ t('transcript.history.title') }}</h3>
        <p class="mt-1 text-sm text-[#706477]">{{ t('transcript.history.help') }}</p></div>
      <div class="grid gap-3 md:grid-cols-2">
        <label class="text-sm font-semibold">{{ t('transcript.history.school') }}<input class="history-input" maxlength="255" [(ngModel)]="year.schoolName" [disabled]="disabled" /></label>
        <label class="text-sm font-semibold">{{ t('transcript.history.displayMode') }}<select class="history-input" [(ngModel)]="year.displayMode" [disabled]="disabled">
          <option value="grades">{{ t('transcript.history.grades') }}</option><option value="narrative">{{ t('transcript.history.narrative') }}</option></select></label>
      </div>
      <label class="block text-sm font-semibold">{{ t('transcript.history.studyNotes') }}<textarea class="history-input" rows="3" maxlength="2000" [(ngModel)]="year.studyNotes" [disabled]="disabled"></textarea></label>
      <label class="block text-sm font-semibold">{{ t('transcript.history.sourceUrl') }}<input class="history-input" type="url" maxlength="2048" placeholder="https://…" [(ngModel)]="year.sourceTranscriptUrl" [disabled]="disabled" /></label>
      @if (year.displayMode !== 'narrative') {
        <div class="overflow-x-auto rounded-lg border border-[#ded6e3] bg-white">
          <table class="w-full min-w-[920px] text-left text-sm"><thead class="bg-[#f1eaf4]"><tr>
            <th class="p-2">{{ t('transcript.subject') }}</th><th class="p-2">{{ t('transcript.history.scale') }}</th><th class="p-2">S1F</th><th class="p-2">S2F</th><th class="p-2">YR</th><th class="p-2">{{ t('transcript.credit') }}</th><th class="p-2"><span class="sr-only">{{ t('transcript.history.removeSubject') }}</span></th>
          </tr></thead><tbody>@for (row of year.historicalSubjects; track row.subjectCode; let index = $index) {
            <tr class="border-t border-[#e8e1eb]">
              <td class="p-2"><input class="history-input min-w-52" [attr.aria-label]="t('transcript.subject')" maxlength="255" [(ngModel)]="row.subjectName" [disabled]="disabled" /></td>
              <td class="p-2"><select class="history-input min-w-36" [attr.aria-label]="t('transcript.history.scale')" [(ngModel)]="row.scale" [disabled]="disabled">@for (scale of scales; track scale) { <option [value]="scale">{{ t('transcript.history.scales.' + scale) }}</option> }</select></td>
              <td class="p-2"><input class="history-input w-20" aria-label="S1F" maxlength="10" [(ngModel)]="row.semester1" [disabled]="disabled" /></td>
              <td class="p-2"><input class="history-input w-20" aria-label="S2F" maxlength="10" [(ngModel)]="row.semester2" [disabled]="disabled" /></td>
              <td class="p-2"><input class="history-input w-20" aria-label="YR" maxlength="10" [(ngModel)]="row.fullYear" [disabled]="disabled" /></td>
              <td class="p-2"><input class="history-input w-20" type="number" min="0" max="2" step="0.5" [attr.aria-label]="t('transcript.credit')" [(ngModel)]="row.credit" [disabled]="disabled" /></td>
              <td class="p-2"><button type="button" class="p-2 text-xl text-[#8b2727]" [attr.aria-label]="t('transcript.history.removeSubject')" [disabled]="disabled" (click)="year.historicalSubjects!.splice(index, 1)">×</button></td>
            </tr>
          }</tbody></table>
        </div>
        <button type="button" class="rounded-lg border border-[#d8cede] bg-white px-3 py-2 text-sm font-semibold text-[#32124f] disabled:opacity-40" [disabled]="disabled || (year.historicalSubjects?.length || 0) >= 100" (click)="add()">{{ t('transcript.history.addSubject') }}</button>
      }
    </section>
  `,
  styles: `.history-input { display: block; width: 100%; margin-top: .35rem; border: 1px solid #d8cede; border-radius: .4rem; padding: .55rem; background: white; color: #35293b; font-size: .85rem; font-weight: 400; }`,
})
export class TranscriptHistoryEditorComponent implements OnInit {
  @Input({ required: true }) year!: TranscriptYearRecord;
  @Input({ required: true }) gradeLevel!: string;
  @Input() disabled = false;
  private readonly language = inject(LanguageService);
  readonly scales = HISTORICAL_SCALES;
  ngOnInit(): void { this.year.gradeLevel ||= this.gradeLevel; this.year.historicalSubjects ||= []; this.year.displayMode ||= 'grades'; }
  t(key: string): string { return this.language.t(key); }
  add(): void {
    if (this.disabled || (this.year.historicalSubjects?.length || 0) >= 100) return;
    (this.year.historicalSubjects ||= []).push({ subjectCode: `transfer-${crypto.randomUUID()}`, subjectName: '', scale: 'ten-point', credit: 1 });
  }
}
