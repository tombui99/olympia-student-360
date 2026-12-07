import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { BASE_PATH } from '../api/variables';

export type GuideLanguage = 'en' | 'vi';
export interface RichTextOperation { insert: string; attributes?: Record<string, string | number | boolean>; }
export interface RichTextDocument { ops: RichTextOperation[]; }
export interface GuideChapter { id: string; title: string; content: RichTextDocument; }
export interface UserGuide {
  language: GuideLanguage;
  revision: number;
  canEdit: boolean;
  updatedAtUtc: string | null;
  updatedBy: string | null;
  chapters: GuideChapter[];
}

@Injectable({ providedIn: 'root' })
export class UserGuideService {
  private readonly http = inject(HttpClient);
  private readonly basePath = inject(BASE_PATH);

  load(language: GuideLanguage) { return this.http.get<UserGuide>(`${this.basePath}/api/user-manual/${language}`); }
  save(language: GuideLanguage, revision: number, chapters: GuideChapter[]) {
    return this.http.put<UserGuide>(`${this.basePath}/api/user-manual/${language}`, { revision, chapters });
  }
}
