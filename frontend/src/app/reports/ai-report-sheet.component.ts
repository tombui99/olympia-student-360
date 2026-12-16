import { NgIf } from '@angular/common';
import { HttpResponse } from '@angular/common/http';
import { Component, DestroyRef, ElementRef, computed, inject, input, signal, viewChild } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Observable } from 'rxjs';
import { LanguageService } from '../core/language/language.service';
import { AiReportOptions } from './report-builder.service';

@Component({
  selector: 'app-ai-report-sheet',
  imports: [FormsModule, NgIf],
  template: `
    <dialog
      #panel
      class="no-print fixed inset-y-0 right-0 left-auto m-0 h-dvh max-h-none w-full max-w-xl bg-white shadow-[0_24px_80px_rgba(36,24,47,0.28)]"
      [attr.aria-label]="languageService.t('workspace.aiReport.title')"
      (cancel)="onCancel($event)"
      (click)="onBackdropClick($event)"
    >
      <div class="flex h-full flex-col">
        <div class="flex items-start justify-between gap-4 border-b border-[#ebe6ef] px-6 py-5">
          <div>
            <p class="text-sm uppercase tracking-[0.18em] text-[#8a6811]">
              {{ languageService.t('workspace.aiReport.eyebrow') }}
            </p>
            <h3 class="mt-2 text-2xl font-semibold text-[#32124f]">
              {{ languageService.t('workspace.aiReport.title') }}
            </h3>
            <p class="mt-1 text-sm leading-6 text-[#6f6877]">
              {{ languageService.t(isWorkspace() ? 'workspace.aiReport.description' : 'reports.aiReport.description') }}
            </p>
          </div>
          <button
            class="grid h-10 w-10 shrink-0 place-items-center rounded-full border border-[#d8d0df] text-lg font-semibold text-[#32124f]"
            type="button"
            [attr.aria-label]="languageService.t('workspace.aiReport.close')"
            [disabled]="loading()"
            (click)="close()"
          >×</button>
        </div>

        <form class="flex min-h-0 flex-1 flex-col" (ngSubmit)="generate()">
          <div class="min-h-0 flex-1 space-y-5 overflow-y-auto px-6 py-5">
            <div class="rounded-md border border-[#eadcae] bg-[#fff8e1] px-4 py-3 text-sm leading-6 text-[#74570c]">
              {{ isWorkspace()
                    ? languageService.t('workspace.aiReport.dataNotice').replace('{charts}', workspaceChartCount()?.toString() ?? '0')
                    : languageService.t('reports.aiReport.dataNotice') }}
            </div>

            <p *ngIf="error()" role="alert" class="rounded-md bg-red-50 px-4 py-3 text-sm text-red-700">
              {{ error() }}
            </p>

            <div class="grid gap-4 sm:grid-cols-2">
              <label class="block text-sm font-medium text-[#34243d]">
                {{ languageService.t('workspace.aiReport.language') }}
                <select class="mt-2 w-full rounded-md border border-[#d8d0df] bg-white px-4 py-3 outline-none focus:border-[#6d3a91]" name="aiLanguage" [(ngModel)]="draft.language">
                  <option value="vi">{{ languageService.t('workspace.aiReport.language.vi') }}</option>
                  <option value="en">{{ languageService.t('workspace.aiReport.language.en') }}</option>
                </select>
              </label>
              <label class="block text-sm font-medium text-[#34243d]">
                {{ languageService.t('workspace.aiReport.audience') }}
                <select class="mt-2 w-full rounded-md border border-[#d8d0df] bg-white px-4 py-3 outline-none focus:border-[#6d3a91]" name="aiAudience" [(ngModel)]="draft.audience">
                  <option value="leadership">{{ languageService.t('workspace.aiReport.audience.leadership') }}</option>
                  <option value="teachers">{{ languageService.t('workspace.aiReport.audience.teachers') }}</option>
                  <option value="parents">{{ languageService.t('workspace.aiReport.audience.parents') }}</option>
                </select>
              </label>
              <label class="block text-sm font-medium text-[#34243d]">
                {{ languageService.t('workspace.aiReport.tone') }}
                <select class="mt-2 w-full rounded-md border border-[#d8d0df] bg-white px-4 py-3 outline-none focus:border-[#6d3a91]" name="aiTone" [(ngModel)]="draft.tone">
                  <option value="constructive">{{ languageService.t('workspace.aiReport.tone.constructive') }}</option>
                  <option value="formal">{{ languageService.t('workspace.aiReport.tone.formal') }}</option>
                  <option value="concise">{{ languageService.t('workspace.aiReport.tone.concise') }}</option>
                </select>
              </label>
              <label class="block text-sm font-medium text-[#34243d]">
                {{ languageService.t('workspace.aiReport.detail') }}
                <select class="mt-2 w-full rounded-md border border-[#d8d0df] bg-white px-4 py-3 outline-none focus:border-[#6d3a91]" name="aiDetail" [(ngModel)]="draft.detailLevel">
                  <option value="brief">{{ languageService.t('workspace.aiReport.detail.brief') }}</option>
                  <option value="standard">{{ languageService.t('workspace.aiReport.detail.standard') }}</option>
                  <option value="detailed">{{ languageService.t('workspace.aiReport.detail.detailed') }}</option>
                </select>
              </label>
            </div>

            <label class="block text-sm font-medium text-[#34243d]">
              {{ languageService.t('workspace.aiReport.focus') }}
              <select class="mt-2 w-full rounded-md border border-[#d8d0df] bg-white px-4 py-3 outline-none focus:border-[#6d3a91]" name="aiFocus" [(ngModel)]="draft.focus">
                @for (focus of focusOptions; track focus) {
                  <option [value]="focus">{{ languageService.t('workspace.aiReport.focus.' + focus) }}</option>
                }
              </select>
            </label>

            <label class="flex cursor-pointer items-start gap-3 rounded-md border border-[#e7e0eb] bg-[#faf9f6] p-4 text-sm text-[#34243d]">
              <input class="mt-1" type="checkbox" name="aiRecommendations" [(ngModel)]="draft.includeRecommendations" />
              <span>
                <span class="block font-semibold text-[#32124f]">{{ languageService.t('workspace.aiReport.recommendations') }}</span>
                <span class="mt-1 block leading-5 text-[#7c7284]">{{ languageService.t(isWorkspace() ? 'workspace.aiReport.recommendationsHint' : 'reports.aiReport.recommendationsHint') }}</span>
              </span>
            </label>
          </div>

          <div class="flex flex-wrap items-center justify-end gap-2 border-t border-[#ebe6ef] bg-[#faf9f6] px-6 py-4">
            <button class="rounded-md border border-[#d8d0df] px-5 py-3 text-sm font-semibold text-[#32124f]" type="button" [disabled]="loading()" (click)="close()">
              {{ languageService.t('workspace.cancel') }}
            </button>
            <button class="inline-flex items-center gap-2 rounded-md bg-[#32124f] px-5 py-3 text-sm font-semibold text-white disabled:cursor-not-allowed disabled:opacity-45" type="submit" [disabled]="loading() || workspaceChartCount() === 0">
              <svg *ngIf="loading()" class="h-4 w-4 animate-spin" viewBox="0 0 24 24" fill="none" aria-hidden="true"><circle class="opacity-30" cx="12" cy="12" r="9" stroke="currentColor" stroke-width="3"/><path d="M21 12a9 9 0 0 0-9-9" stroke="currentColor" stroke-width="3" stroke-linecap="round"/></svg>
              {{ languageService.t(loading() ? 'workspace.aiReport.generating' : 'workspace.aiReport.generate') }}
            </button>
          </div>
        </form>
      </div>
    </dialog>
  `,
  styles: `
    dialog::backdrop { background: rgb(36 24 47 / 35%); }

    @media (prefers-reduced-motion: no-preference) {
      dialog[open] { animation: slide-in 260ms cubic-bezier(0.22, 1, 0.36, 1); }
      @keyframes slide-in {
        from { transform: translateX(100%); }
      }
    }
  `,
})
export class AiReportSheetComponent {
  readonly languageService = inject(LanguageService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly panel = viewChild.required<ElementRef<HTMLDialogElement>>('panel');
  readonly workspaceChartCount = input<number | null>(null);
  readonly isWorkspace = computed(() => this.workspaceChartCount() !== null);
  readonly loading = signal(false);
  readonly error = signal<string | null>(null);
  readonly focusOptions: readonly AiReportOptions['focus'][] = ['balanced', 'patterns', 'strengths', 'concerns', 'data-quality'];
  draft = this.defaultAiReportDraft();
  private request?: (options: AiReportOptions) => Observable<HttpResponse<Blob>> | null;
  private reportTitle = '';

  open(title: string, request: (options: AiReportOptions) => Observable<HttpResponse<Blob>> | null): void {
    const dialog = this.panel().nativeElement;
    if (dialog.open) return;
    this.reportTitle = title;
    this.request = request;
    this.draft = this.defaultAiReportDraft();
    this.error.set(null);
    dialog.showModal();
  }

  close(): void {
    if (this.loading()) return;
    this.panel().nativeElement.close();
    this.request = undefined;
  }

  onCancel(event: Event): void {
    event.preventDefault();
    event.stopPropagation();
    this.close();
  }

  onBackdropClick(event: MouseEvent): void {
    if (event.target === this.panel().nativeElement) this.close();
  }

  generate(): void {
    if (this.loading() || !this.request) return;

    const response$ = this.request({ ...this.draft });
    if (!response$) {
      this.error.set(this.languageService.t('workspace.aiReport.noData'));
      return;
    }

    this.loading.set(true);
    this.error.set(null);
    response$.pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: ({ body, headers }) => {
        this.loading.set(false);
        if (!body?.size) {
          this.error.set(this.languageService.t('workspace.aiReport.error'));
          return;
        }

        const url = URL.createObjectURL(body);
        const link = document.createElement('a');
        link.href = url;
        link.download = this.downloadFilename(headers.get('content-disposition'), this.reportTitle);
        document.body.appendChild(link);
        link.click();
        link.remove();
        window.setTimeout(() => URL.revokeObjectURL(url), 0);
        this.close();
      },
      error: (error: { status?: number }) => {
        this.loading.set(false);
        this.error.set(this.languageService.t(
          error.status === 503 ? 'workspace.aiReport.notConfigured' : 'workspace.aiReport.error',
        ));
      },
    });
  }

  private defaultAiReportDraft(): AiReportOptions {
    return {
      language: this.languageService.language() === 'vi' ? 'vi' : 'en',
      audience: 'leadership',
      tone: 'constructive',
      detailLevel: 'standard',
      focus: 'balanced',
      includeRecommendations: true,
    };
  }

  private downloadFilename(contentDisposition: string | null, reportTitle: string): string {
    if (contentDisposition) {
      const encoded = /filename\*=UTF-8''([^;]+)/i.exec(contentDisposition)?.[1];
      if (encoded) {
        try {
          return decodeURIComponent(encoded);
        } catch {
          // Fall back to the regular filename or a locally generated safe name.
        }
      }

      const regular = /filename="?([^";]+)"?/i.exec(contentDisposition)?.[1]?.trim();
      if (regular) {
        return regular;
      }
    }

    const safeTitle = reportTitle
      .normalize('NFD')
      .replace(/[\u0300-\u036f]/g, '')
      .replace(/[^a-zA-Z0-9]+/g, '-')
      .replace(/^-+|-+$/g, '')
      .toLowerCase() || 'report';
    return `${safeTitle}-ai-report.docx`;
  }

}
