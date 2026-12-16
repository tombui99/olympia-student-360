import { HttpClient, HttpParams } from '@angular/common/http';
import { inject, Injectable } from '@angular/core';
import { Observable, shareReplay } from 'rxjs';
import { BASE_PATH } from '../api/variables';
import { AssessmentCategory } from './assessment-categories';

export type LearningReportKey =
  | 'missing-frequency' | 'homework-achievement' | 'reading-completion'
  | 'grading-coverage' | 'class-assessment';

export interface LearningReportQuery {
  reportKey: LearningReportKey;
  academicYear: string;
  term: string;
  month: number | null;
  weekStart: string | null;
  courseIds: number[];
  subaccountIds: number[];
  assignmentIds: number[];
  assignmentGroupNames: string[];
  assessmentCategory: AssessmentCategory;
  maxMissing: number;
  minScore: number;
  minCompletion: number;
  page: number;
  pageSize?: number;
  export?: boolean;
  detailSubjectId?: number | null;
  grade?: string | null;
  homeroom?: string | null;
}

export interface LearningCourseOption { id: number; name: string; accountIds: number[]; groups: string[]; }
export interface LearningSubaccountOption {
  id: number;
  name: string;
  path: string;
  accountIds: number[];
  gradeLevels: string[];
}
export interface LearningAssignmentOption { id: number; courseId: number; name: string; }
export interface LearningReportOptions {
  courses: LearningCourseOption[];
  subaccounts: LearningSubaccountOption[];
  assignmentGroups: string[];
  assessmentCategories: Array<AssessmentCategory>;
  groupCategories: Record<string, AssessmentCategory[]>;
}
export interface LearningReportRow {
  studentId: number | null;
  sisUserId: string | null;
  name: string;
  grade: string | null;
  homeroom: string | null;
  course: string | null;
  offlineGraded: number;
  scoredStudents: number;
  missing: number;
  submitted: number;
  graded: number;
  score: number | null;
  rate: number | null;
  status: 'green' | 'amber' | 'red' | 'review';
}
export interface LearningReportResult {
  summarySubjects?: { id: number; name: string }[] | null;
  classSummary?: HomeworkSummaryClass[] | null;
  missingSummary?: { course: string | null; grade: string | null; homeroom: string | null; students: number }[] | null;
  rows: LearningReportRow[];
  totalCount: number;
  aggregateAvailable: boolean;
  notice: string | null;
  page: number;
  pageSize: number;
}
export interface HomeworkSummaryClass {
  grade: string | null;
  homeroom: string | null;
  cells: { subjectId: number; students: number; scoredStudents: number; achievedStudents: number; rate: number | null }[];
}

@Injectable({ providedIn: 'root' })
export class LearningReportsService {
  private readonly http = inject(HttpClient);
  private readonly basePath = inject(BASE_PATH);
  private readonly url = `${this.basePath}/api/learning-reports`;
  private readonly optionsRequest = this.http.get<LearningReportOptions>(`${this.url}/options`).pipe(
    shareReplay({ bufferSize: 1, refCount: false }),
  );

  options(): Observable<LearningReportOptions> {
    return this.optionsRequest;
  }
  assignments(courseIds: number[], groups: string[], search: string, selected: number[]): Observable<LearningAssignmentOption[]> {
    let params = new HttpParams();
    for (const id of courseIds) params = params.append('courseIds', id);
    for (const group of groups) params = params.append('groups', group);
    for (const id of selected) params = params.append('selectedIds', id);
    if (search.trim()) params = params.set('search', search.trim());
    return this.http.get<LearningAssignmentOption[]>(`${this.url}/assignments`, { params });
  }
  run(query: LearningReportQuery): Observable<LearningReportResult> {
    return this.http.post<LearningReportResult>(`${this.url}/run`, query);
  }
}
