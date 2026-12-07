import { AfterViewInit, Component, ElementRef, EventEmitter, Input, OnChanges, OnDestroy, Output, ViewChild, signal } from '@angular/core';
import type Quill from 'quill';
import type { Op } from 'quill';
import { LanguageService } from '../core/language/language.service';
import { RichTextDocument } from './user-guide.service';
import { safeGuideLink } from './user-guide-content';

@Component({
  selector: 'app-guide-rich-text',
  template: `
    <div class="guide-rich-text" [class.guide-rich-text-editing]="!readOnly">
      <div #toolbar class="guide-toolbar" role="toolbar" [hidden]="readOnly" [attr.aria-label]="language.t('guide.formatting')">
        <span class="ql-formats">
          <select class="ql-header" [attr.aria-label]="language.t('guide.heading')">
            <option value="" selected>{{ language.t('guide.paragraph') }}</option>
            <option value="1">{{ language.t('guide.heading') }} 1</option>
            <option value="2">{{ language.t('guide.heading') }} 2</option>
            <option value="3">{{ language.t('guide.heading') }} 3</option>
          </select>
        </span>
        <span class="ql-formats">
          <button type="button" class="ql-bold" [attr.aria-label]="language.t('guide.bold')" [title]="language.t('guide.bold')"></button>
          <button type="button" class="ql-italic" [attr.aria-label]="language.t('guide.italic')" [title]="language.t('guide.italic')"></button>
          <button type="button" class="ql-underline" [attr.aria-label]="language.t('guide.underline')" [title]="language.t('guide.underline')"></button>
          <button type="button" class="ql-strike" [attr.aria-label]="language.t('guide.strike')" [title]="language.t('guide.strike')"></button>
        </span>
        <span class="ql-formats">
          <button type="button" class="ql-list" value="ordered" [attr.aria-label]="language.t('guide.numberedList')" [title]="language.t('guide.numberedList')"></button>
          <button type="button" class="ql-list" value="bullet" [attr.aria-label]="language.t('guide.bulletList')" [title]="language.t('guide.bulletList')"></button>
          <button type="button" class="ql-blockquote" [attr.aria-label]="language.t('guide.quote')" [title]="language.t('guide.quote')"></button>
          <button type="button" class="ql-link" [attr.aria-label]="language.t('guide.link')" [title]="language.t('guide.link')"></button>
          <button type="button" class="ql-clean" [attr.aria-label]="language.t('guide.clearFormat')" [title]="language.t('guide.clearFormat')"></button>
        </span>
        <span class="ql-formats">
          <button type="button" class="guide-history" [attr.aria-label]="language.t('guide.undo')" [title]="language.t('guide.undo')" (click)="undo()">↶</button>
          <button type="button" class="guide-history" [attr.aria-label]="language.t('guide.redo')" [title]="language.t('guide.redo')" (click)="redo()">↷</button>
        </span>
      </div>
      @if (error()) { <p role="alert" class="px-4 py-3 text-sm text-red-700">{{ language.t(error()!) }}</p> }
      @if (loading()) { <p role="status" class="px-4 py-6 text-sm text-[#746a7c]">{{ language.t('guide.loadingEditor') }}</p> }
      <div #editor></div>
    </div>
  `,
  styles: ':host { display: block; min-width: 0; }',
})
export class GuideRichTextComponent implements AfterViewInit, OnChanges, OnDestroy {
  @Input() content: RichTextDocument = { ops: [{ insert: '\n' }] };
  @Input() readOnly = true;
  @Input() disabled = false;
  @Output() contentChange = new EventEmitter<RichTextDocument>();
  @ViewChild('toolbar', { static: true }) toolbar!: ElementRef<HTMLElement>;
  @ViewChild('editor', { static: true }) editor!: ElementRef<HTMLElement>;
  readonly error = signal<string | null>(null);
  readonly loading = signal(true);
  private quill?: Quill;
  private lastContent = '';
  private destroyed = false;
  private readonly onTextChange = () => {
    if (!this.quill || this.readOnly || this.disabled) return;
    const content = this.quill.getContents() as RichTextDocument;
    this.lastContent = JSON.stringify(content);
    this.contentChange.emit(content);
  };

  constructor(readonly language: LanguageService) {}

  async ngAfterViewInit(): Promise<void> {
    try {
      const { default: Quill } = await import('quill');
      if (this.destroyed) return;
      this.quill = new Quill(this.editor.nativeElement, {
        theme: 'snow', readOnly: this.readOnly || this.disabled,
        formats: ['header', 'bold', 'italic', 'underline', 'strike', 'blockquote', 'list', 'indent', 'align', 'link'],
        modules: { toolbar: this.readOnly ? false : { container: this.toolbar.nativeElement, handlers: { link: (enabled: boolean) => this.addLink(enabled) } }, history: { userOnly: true } },
      });
      this.quill.root.setAttribute('role', this.readOnly ? 'document' : 'textbox');
      this.quill.root.setAttribute('aria-label', this.language.t(this.readOnly ? 'guide.topicContent' : 'guide.editorContent'));
      if (!this.readOnly) this.quill.root.setAttribute('aria-multiline', 'true');
      this.syncContent();
      this.quill.on('text-change', this.onTextChange);
      this.labelToolbar();
    } catch { this.error.set('guide.editorLoadError'); }
    finally { this.loading.set(false); }
  }

  ngOnChanges(): void {
    this.syncContent();
    this.quill?.enable(!this.readOnly && !this.disabled);
    if (this.toolbar) {
      for (const control of this.toolbar.nativeElement.querySelectorAll<HTMLButtonElement | HTMLSelectElement>('button, select')) control.disabled = this.disabled;
    }
  }

  private syncContent(): void {
    if (!this.quill || this.lastContent === JSON.stringify(this.content)) return;
    this.quill.setContents(this.content.ops as Op[], 'silent');
    this.quill.history.clear();
    this.lastContent = JSON.stringify(this.content);
  }

  private labelToolbar(): void {
    // Quill's theme replaces the native heading select with an accessible picker.
    const picker = this.toolbar.nativeElement.querySelector('.ql-picker-label');
    picker?.setAttribute('aria-label', this.language.t('guide.heading'));
    const labels = [this.language.t('guide.paragraph'), ...[1, 2, 3].map(level => `${this.language.t('guide.heading')} ${level}`)];
    this.toolbar.nativeElement.querySelectorAll('.ql-header option').forEach((option, index) => option.setAttribute('data-label', labels[index]));
    this.toolbar.nativeElement.querySelectorAll('.ql-picker-item').forEach((item, index) => item.setAttribute('data-label', labels[index]));
    picker?.setAttribute('data-label', this.language.t('guide.paragraph'));
  }

  private addLink(enabled: boolean): void {
    if (!this.quill || this.disabled) return;
    if (!enabled) { this.quill.format('link', false, 'user'); return; }
    const selection = this.quill.getSelection(true);
    const url = window.prompt(this.language.t('guide.linkPrompt'), 'https://')?.trim();
    if (!url) return;
    if (!safeGuideLink(url)) { this.error.set('guide.invalidLink'); return; }
    this.error.set(null);
    this.quill.setSelection(selection, 'silent');
    if (selection.length) this.quill.format('link', url, 'user');
    else this.quill.insertText(selection.index, url, { link: url }, 'user');
  }

  undo(): void { if (!this.disabled) this.quill?.history.undo(); }
  redo(): void { if (!this.disabled) this.quill?.history.redo(); }
  ngOnDestroy(): void { this.destroyed = true; this.quill?.off('text-change', this.onTextChange); }
}
