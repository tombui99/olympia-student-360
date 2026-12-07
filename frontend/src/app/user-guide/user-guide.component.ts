import { Component, HostListener, OnDestroy, OnInit, computed, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Subscription } from 'rxjs';
import { LanguageService } from '../core/language/language.service';
import { GuideRichTextComponent } from './rich-text.component';
import { filterChapters, guideDraftError } from './user-guide-content';
import { GuideChapter, GuideLanguage, RichTextDocument, UserGuide, UserGuideService } from './user-guide.service';

@Component({
  selector: 'app-user-guide',
  imports: [FormsModule, GuideRichTextComponent],
  templateUrl: './user-guide.component.html',
  styles: ':host { display: block; min-width: 0; }',
})
export class UserGuideComponent implements OnInit, OnDestroy {
  readonly manual = signal<UserGuide | null>(null);
  readonly guideLanguage = signal<GuideLanguage>('vi');
  readonly loading = signal(true);
  readonly saving = signal(false);
  readonly error = signal<string | null>(null);
  readonly success = signal(false);
  readonly editing = signal(false);
  readonly preview = signal(false);
  readonly draft = signal<GuideChapter[]>([]);
  readonly selectedId = signal('');
  readonly search = signal('');
  private loadRequest?: Subscription;
  private saveRequest?: Subscription;
  private languageSubscription?: Subscription;

  readonly chapters = computed(() => this.editing() ? this.draft() : this.manual()?.chapters ?? []);
  readonly filteredChapters = computed(() => filterChapters(this.chapters(), this.search()));
  readonly activeChapter = computed(() => this.chapters().find(chapter => chapter.id === this.selectedId()) ?? null);
  readonly dirty = computed(() => this.editing() && JSON.stringify(this.draft()) !== JSON.stringify(this.manual()?.chapters));

  constructor(private readonly service: UserGuideService, readonly language: LanguageService) {}

  ngOnInit(): void {
    this.load(this.language.language());
    this.languageSubscription = this.language.changes.subscribe(language => this.switchLanguage(language));
  }

  load(language: GuideLanguage): void {
    this.loadRequest?.unsubscribe();
    this.guideLanguage.set(language);
    this.manual.set(null);
    this.editing.set(false);
    this.preview.set(false);
    this.loading.set(true);
    this.error.set(null);
    this.success.set(false);
    this.loadRequest = this.service.load(language).subscribe({
      next: manual => {
        this.manual.set(manual);
        this.editing.set(false);
        this.preview.set(false);
        this.search.set('');
        if (!manual.chapters.some(chapter => chapter.id === this.selectedId())) this.selectedId.set(manual.chapters[0]?.id ?? '');
        this.loading.set(false);
      },
      error: () => { this.loading.set(false); this.error.set('guide.loadError'); },
    });
  }

  switchLanguage(language: GuideLanguage): void {
    if (language === this.guideLanguage()) return;
    if (!this.canLeaveGuide()) {
      this.language.use(this.guideLanguage());
      return;
    }
    this.load(language);
  }

  startEditing(): void {
    if (!this.manual()?.canEdit || this.loading()) return;
    this.draft.set(structuredClone(this.manual()!.chapters));
    this.editing.set(true);
    this.preview.set(false);
    this.success.set(false);
  }

  selectChapter(id: string): void { this.selectedId.set(id); }

  updateChapter(changes: Partial<GuideChapter>): void {
    if (this.saving() || !this.editing() || !this.manual()?.canEdit) return;
    this.draft.update(chapters => chapters.map(chapter => chapter.id === this.selectedId() ? { ...chapter, ...changes } : chapter));
    this.success.set(false);
  }

  updateContent(content: RichTextDocument): void { this.updateChapter({ content }); }

  addChapter(): void {
    if (!this.editing() || this.saving() || this.draft().length >= 64) return;
    const chapter: GuideChapter = { id: crypto.randomUUID(), title: this.language.t('guide.newTopic'), content: { ops: [{ insert: '\n' }] } };
    this.draft.update(chapters => [...chapters, chapter]);
    this.selectedId.set(chapter.id);
    this.search.set('');
    this.preview.set(false);
    this.error.set(null);
  }

  moveChapter(delta: number): void {
    if (this.saving()) return;
    const chapters = [...this.draft()];
    const index = chapters.findIndex(chapter => chapter.id === this.selectedId());
    if (index < 0 || index + delta < 0 || index + delta >= chapters.length) return;
    [chapters[index], chapters[index + delta]] = [chapters[index + delta], chapters[index]];
    this.draft.set(chapters);
  }

  removeChapter(): void {
    if (this.saving() || this.draft().length <= 1 || !window.confirm(this.language.t('guide.confirmRemove'))) return;
    const index = this.draft().findIndex(chapter => chapter.id === this.selectedId());
    this.draft.update(chapters => chapters.filter(chapter => chapter.id !== this.selectedId()));
    this.selectedId.set(this.draft()[Math.min(index, this.draft().length - 1)].id);
  }

  discard(): void {
    if (this.saving() || this.dirty() && !window.confirm(this.language.t('guide.confirmDiscard'))) return;
    this.editing.set(false);
    this.preview.set(false);
    this.error.set(null);
    this.search.set('');
    if (!this.manual()?.chapters.some(chapter => chapter.id === this.selectedId())) this.selectedId.set(this.manual()?.chapters[0]?.id ?? '');
  }

  save(): void {
    const manual = this.manual();
    if (!manual?.canEdit || !this.editing() || this.saving() || !this.dirty()) return;
    const error = guideDraftError(this.draft());
    if (error) { this.error.set(error); return; }
    this.saving.set(true);
    this.error.set(null);
    this.saveRequest = this.service.save(manual.language, manual.revision, this.draft()).subscribe({
      next: updated => {
        this.manual.set(updated);
        this.editing.set(false);
        this.preview.set(false);
        this.success.set(true);
        this.saving.set(false);
      },
      error: response => {
        this.saving.set(false);
        this.error.set(response?.status === 409 ? 'guide.conflict' : response?.status === 403 ? 'guide.forbidden' : 'guide.saveError');
      },
    });
  }

  updatedLabel(): string {
    const value = this.manual()?.updatedAtUtc;
    return value ? new Intl.DateTimeFormat(this.language.language() === 'vi' ? 'vi-VN' : 'en-GB', { dateStyle: 'medium', timeStyle: 'short', timeZone: 'Asia/Ho_Chi_Minh' }).format(new Date(value)) : this.language.t('guide.initialEdition');
  }

  canLeaveGuide(): boolean { return !this.saving() && (!this.dirty() || window.confirm(this.language.t('guide.confirmDiscard'))); }

  @HostListener('window:beforeunload', ['$event'])
  beforeUnload(event: BeforeUnloadEvent): void { if (this.dirty() || this.saving()) { event.preventDefault(); event.returnValue = ''; } }

  ngOnDestroy(): void { this.loadRequest?.unsubscribe(); this.saveRequest?.unsubscribe(); this.languageSubscription?.unsubscribe(); }
}

