import { SisTranscriptSummaryComponent } from '../transcripts/sis-transcript-summary.component';
import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Component, computed, inject, OnInit, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { BASE_PATH } from '../api/variables';
import { LanguageService } from '../core/language/language.service';
import { ReportExcelExportService } from './report-excel-export.service';
import { activityWeeks } from './activity-period';
import { SearchableMultiSelectComponent, SearchableSelectOption } from './searchable-multi-select.component';

interface Course { id: number; name: string | null; grade: string | null; enrollmentTermName: string | null }
interface Master { id: number; name: string; grade: string; courseIds: number[] }
interface Options { courses: Course[]; masterClasses: Master[]; subjects: {id: number; name: string}[]; cohorts: {grade: string | null; homeroom: string}[]; academicYears: string[]; canManageMasterClasses: boolean }
interface Assignment { id: number; name: string | null; courseName: string | null; assignmentGroupName: string | null }
interface Row { id: string; studentId: number; studentCode: string; name: string; grade: string | null; homeroom: string | null; courseId: string; courseName: string; assignmentId: string; assignment: string; assignmentGroup: string | null; dueAt: string | null; submittedAt: string | null; score: number | null; pointsPossible: number | null; letter: string | null; workflowState: string | null; missing: boolean; late: boolean; excused: boolean }
interface Page { snapshotId?: number; items: Row[]; summary: {total: number; submitted: number; missing: number; late: number; excused: number}; totalCount: number; page: number; pageSize: number }
interface SemesterRow {
  studentId: number; studentCode: string; sisId: string; name: string; grade: string | null; homeroom: string | null;
  subject: string; canvasCourseCode: string; coursework: Record<string, number | null>; hs2: number | null; hs3: number | null; average: number | null;
}
interface SemesterPage {
  snapshotId: number; canvasSyncUtc?: string | null; completedAtUtc: string; reportVersion: string;
  courseworkColumns: string[]; items: SemesterRow[]; totalCount: number; page: number; pageSize: number;
}
interface Query { snapshotId?: number; academicYear: string; term: string; courseId: number | null; masterClassId: number | null; subjectIds: number[]; allSubjects: boolean; assignmentId: number | null; assignmentSearch?: string; grade: string; homeroom: string; assessmentCategory: string; status: string; month: number | null; weekStart: string | null }

@Component({
  selector: 'app-subject-gradebooks', imports: [FormsModule, RouterLink, SearchableMultiSelectComponent, SisTranscriptSummaryComponent],
  template: `
    <section class="space-y-5 text-[#32124f]">
      <div class="grade-tabs source-tabs" role="tablist" [attr.aria-label]="l('Nguồn điểm', 'Grade source')"
        (keydown)="navigateTabs($event, schoolTab, canvasTab)">
        <button #schoolTab id="school-tab" type="button" role="tab" aria-controls="school-panel"
          [attr.aria-selected]="primary()" [tabIndex]="primary() ? 0 : -1" (click)="primary.set(true)">
          {{ l('Tiểu học · SchoolOnline', 'Primary · SchoolOnline') }}
        </button>
        <button #canvasTab id="canvas-tab" type="button" role="tab" aria-controls="canvas-panel"
          [attr.aria-selected]="!primary()" [tabIndex]="primary() ? -1 : 0" (click)="primary.set(false)">
          {{ l('Khối 5–12 · Canvas', 'Grades 5–12 · Canvas') }}
        </button>
      </div>
      <div id="school-panel" role="tabpanel" aria-labelledby="school-tab" [hidden]="!primary()">
        @if (primary()) { <app-sis-transcript-summary [gradebook]="true" /> }
      </div>
      <div id="canvas-panel" role="tabpanel" aria-labelledby="canvas-tab" [hidden]="primary()" class="space-y-5">
        @if (!primary()) {
          <header class="flex flex-wrap items-start justify-between gap-3">
            <div><p class="text-xs font-bold uppercase tracking-[0.15em] text-[#8a6811]">BCM · Canvas</p><h2 class="mt-2 text-3xl font-semibold">{{ l('Sổ điểm bộ môn', 'Subject gradebooks') }}</h2>
              <p class="mt-2 max-w-3xl text-sm text-[#6f6877]">{{ l('Xem điểm từng bài tập hoặc tổng hợp HS1, HS2, HS3 và ĐTB học kỳ theo môn.', 'View assignment details or semester coursework, midterms, finals and subject averages.') }}</p></div>
            @if (options()?.canManageMasterClasses) { <button class="rounded-md border bg-white px-4 py-2 text-sm font-semibold" (click)="manage.set(!manage())">{{ l('Cấu hình Master Class', 'Configure Master Classes') }}</button> }
          </header>
          @if (error()) { <p role="alert" class="rounded-md bg-red-50 p-4 text-sm text-red-700">{{ error() }} <button class="underline" (click)="loadOptions()">{{ l('Tải lại', 'Reload') }}</button></p> }
          @if (manage() && options()?.canManageMasterClasses) {
            <form class="grid gap-4 rounded-xl border border-[#ded7e4] bg-white p-5" (ngSubmit)="saveMaster()">
              <h3 class="text-lg font-semibold">{{ l('Gom các lớp Canvas thành một sổ điểm', 'Group Canvas classes into one gradebook') }}</h3>
              <p class="text-sm text-[#6f6877]">{{ l('Chọn các lớp con đã được nhà trường xác nhận. Tên và dữ liệu gốc trên Canvas được giữ nguyên.', 'Select child courses confirmed by the school. Original Canvas names and data are preserved.') }}</p>
              <label class="grid gap-1 text-sm">{{ l('Master Class', 'Master Class') }}<select class="rounded-md border p-2" name="editMaster" [ngModel]="editMasterId" (ngModelChange)="editMaster($event)"><option [ngValue]="null">{{ l('Tạo mới', 'Create new') }}</option>@for (master of options()?.masterClasses ?? []; track master.id) { <option [ngValue]="master.id">{{ master.name }}</option> }</select></label>
              <div class="grid gap-4 sm:grid-cols-2"><label class="grid gap-1 text-sm">{{ l('Tên', 'Name') }}<input class="rounded-md border p-2" name="masterName" [(ngModel)]="masterName" required maxlength="255" /></label>
                <label class="grid gap-1 text-sm">{{ l('Khối', 'Grade') }}<select class="rounded-md border p-2" name="masterGrade" [(ngModel)]="masterGrade" (ngModelChange)="masterCourses.set([])" required><option value="">—</option>@for (grade of allGrades; track grade) { <option [value]="grade">{{ grade }}</option> }</select></label></div>
              <div class="grid max-h-72 gap-2 overflow-auto sm:grid-cols-2">@for (course of masterCourseChoices(); track course.id) {
                <label class="flex items-center gap-2 rounded-md border p-3 text-sm"><input type="checkbox" class="accent-[#4b2070]" [checked]="masterCourses().includes(course.id)" (change)="toggleMasterCourse(course.id)" /><span>{{ course.name }} <span class="text-xs text-[#817589]">{{ course.enrollmentTermName }}</span></span></label>
              }</div>
              <div><button class="rounded-md bg-[#32124f] px-4 py-2 text-sm text-white disabled:opacity-50" [disabled]="savingMaster() || !masterCourses().length">{{ l('Lưu Master Class', 'Save Master Class') }}</button></div>
            </form>
          }
          <div class="rounded-xl border border-[#ded7e4] bg-white">
            <div class="grade-tabs view-tabs" role="tablist" [attr.aria-label]="l('Chế độ xem', 'View')"
              (keydown)="navigateTabs($event, detailsTab, summaryTab)">
              <button #detailsTab id="details-tab" type="button" role="tab" aria-controls="gradebook-panel"
                [attr.aria-selected]="!semesterView()" [tabIndex]="semesterView() ? -1 : 0" (click)="switchView(false)">
                {{ l('Chi tiết bài tập', 'Assignment details') }}
              </button>
              <button #summaryTab id="summary-tab" type="button" role="tab" aria-controls="gradebook-panel"
                [attr.aria-selected]="semesterView()" [tabIndex]="semesterView() ? 0 : -1" (click)="switchView(true)">
                {{ l('Tổng hợp điểm học kỳ', 'Semester summary') }}
              </button>
            </div>
            <div id="gradebook-panel" role="tabpanel" [attr.aria-labelledby]="semesterView() ? 'summary-tab' : 'details-tab'">
              <form class="p-5" (ngSubmit)="run(1)">
                <div class="grid min-w-0 items-start gap-4 sm:grid-cols-2 xl:grid-cols-4 [&>*]:min-w-0 [&_label]:grid [&_label]:gap-1 [&_label]:text-sm [&_select]:h-11 [&_select]:min-w-0 [&_select]:rounded-md [&_select]:border [&_select]:bg-white [&_select]:p-2">
                  <label>{{ l('Năm học', 'School year') }}<select name="year" [(ngModel)]="query.academicYear" (ngModelChange)="periodChanged()">@for (year of years(); track year) { <option [value]="year">{{ year }}</option> }</select></label>
                  <label>{{ l('Học kỳ', 'Semester') }}<select name="term" [(ngModel)]="query.term">@if (!semesterView()) { <option value="all">{{ l('Cả năm', 'Full year') }}</option> }<option value="hk1">{{ l('Học kỳ 1', 'Semester 1') }}</option><option value="hk2">{{ l('Học kỳ 2', 'Semester 2') }}</option></select></label>
                  <app-searchable-multi-select [label]="l('Môn học', 'Subjects')"
                    [searchPlaceholder]="l('Tìm và chọn môn…', 'Search and select subjects…')"
                    [emptySelectionLabel]="l('Tất cả môn', 'All subjects')" [options]="subjectChoices()"
                    [selected]="query.subjectIds" (selectedChange)="selectSubjects($event)" />
                  @if (!semesterView()) {
                  <app-searchable-multi-select
                    [label]="l('Sổ điểm / Master Class', 'Gradebook / Master Class')"
                    [searchPlaceholder]="l('Tìm lớp hoặc Master Class…', 'Search courses or Master Classes…')"
                    [emptySelectionLabel]="l('Chọn theo môn ở trên', 'Use subject selection')"
                    [multiple]="false" [options]="gradebookChoices()" [selected]="gradebook ? [gradebook] : []"
                    (selectedChange)="selectGradebook($event[0]?.toString() ?? '')" />
                  }
                  <label>{{ l('Khối', 'Grade') }}<select name="grade" [(ngModel)]="query.grade" (ngModelChange)="query.homeroom = ''"><option value="">{{ l('Tất cả khối', 'All grades') }}</option>@for (grade of grades(); track grade) { <option [value]="grade">{{ grade }}</option> }</select></label>
                  <label>{{ l('Lớp chủ nhiệm', 'Homeroom') }}<select name="homeroom" [(ngModel)]="query.homeroom"><option value="">{{ l('Tất cả lớp', 'All classes') }}</option>@for (homeroom of homerooms(); track homeroom) { <option [value]="homeroom">{{ homeroom }}</option> }</select></label>
                  @if (!semesterView()) {
                  <label>{{ l('Hệ số / đầu điểm', 'Coefficient / assessment') }}<select name="category" [(ngModel)]="query.assessmentCategory">@for (category of categories; track category) { <option [value]="category">{{ category === 'all' ? l('Tất cả', 'All') : category === 'GPA' ? l('Nhóm bài tập GPA', 'GPA assignment group') : category }}</option> }</select></label>
                  <label>{{ l('Trạng thái nộp bài', 'Submission status') }}<select name="status" [(ngModel)]="query.status">@for (status of statuses; track status) { <option [value]="status">{{ statusLabel(status) }}</option> }</select></label>
                  <label>{{ l('Tháng', 'Month') }}<select name="month" [(ngModel)]="query.month" (ngModelChange)="query.weekStart = null"><option [ngValue]="null">{{ l('Tất cả tháng', 'All months') }}</option>@for (month of months; track month) { <option [ngValue]="month">{{ monthLabel(month) }}</option> }</select></label>
                  <label>{{ l('Tuần', 'Week') }}<select name="week" [(ngModel)]="query.weekStart"><option [ngValue]="null">{{ l('Tất cả tuần', 'All weeks') }}</option>@for (week of weeks(); track week.value) { <option [ngValue]="week.value">{{ week.label }}</option> }</select></label>
                  <label>{{ l('Tìm bài tập', 'Find assignment') }}<input class="h-11 rounded-md border p-2" placeholder="{{ l('Nhập tên bài tập…', 'Enter assignment name…') }}" name="assignmentSearch" [(ngModel)]="assignmentSearch" (ngModelChange)="searchAssignments()" maxlength="100" /></label>
                  <label>{{ l('Bài tập', 'Assignment') }}<select name="assignment" [(ngModel)]="query.assignmentId" (focus)="ensureAssignments()">
                    <option [ngValue]="null">{{ assignmentPending() ? l('Đang tải…', 'Loading…') : assignmentSearch.trim() ? l('Tất cả bài tập khớp tên', 'All matching assignments') : l('Tất cả bài tập', 'All assignments') }}</option>@for (assignment of assignments(); track assignment.id) { <option [ngValue]="assignment.id">{{ assignment.name }} · {{ assignment.courseName }}</option> }</select></label>
                  }
                </div>
                @if (semesterView()) {
                  <p class="mt-4 text-xs leading-5 text-[#817589]">{{ l('Điểm từng nhóm HS1, HS2 và HS3 bằng tổng điểm đạt được chia cho tổng điểm tối đa, quy về thang 10 và làm tròn một chữ số thập phân. Bỏ qua bài được miễn, chưa chấm hoặc không tính vào điểm tổng kết. ĐTB học kỳ lấy theo Học bạ.', 'Each HS1, HS2 and HS3 group uses total earned points divided by total possible points, scaled to 10 and rounded to one decimal. Excused, ungraded and excluded work is skipped. The semester average comes from the transcript.') }}</p>
                } @else {
                <p class="mt-4 text-xs leading-5 text-[#817589]">{{ l('HS1: điểm quá trình. HS2: giữa kỳ. HS3: cuối kỳ. Học kỳ lấy theo nhóm điểm Canvas, sau đó theo hạn nộp. Tuần/tháng dùng hạn nộp riêng của học sinh nếu có. Điểm hiển thị theo thang gốc của từng bài tập.', 'HS1: coursework. HS2: midterm. HS3: final. Semester follows the Canvas group label, then the due date. Week/month filters use due dates including student overrides. Marks retain each assignment’s original scale.') }}</p>
                }
                <div class="mt-4 flex flex-wrap items-center gap-2">
                  <button type="submit" class="rounded-md bg-[#32124f] px-5 py-2.5 text-sm font-semibold text-white disabled:opacity-50" [disabled]="loading() || !options()">{{ semesterView() ? l('Xem bảng điểm', 'View summary') : l('Xem sổ điểm', 'View gradebook') }}</button>
                  <button type="button" class="rounded-md border border-[#32124f] bg-white px-5 py-2.5 text-sm font-semibold text-[#32124f] disabled:opacity-50" [disabled]="exporting() || loading() || !(semesterView() ? semesterData()?.totalCount : data()?.totalCount)" (click)="exportExcel()">{{ exporting() ? l('Đang xuất…', 'Exporting…') : l('Xuất Excel', 'Export Excel') }}</button>
                </div>
              </form>
            </div>
          </div>
          @if (loading()) { <p role="status" class="p-5 text-sm">{{ l('Đang tải…', 'Loading…') }}</p> }
          @if (semesterData(); as result) {
            <div class="overflow-hidden rounded-xl border border-[#e5dce9] bg-white">
              <h3 class="p-4 font-semibold">{{ applied?.academicYear }} · {{ applied?.term?.toUpperCase() }} · {{ subjectNames(applied) }}
                @if (applied?.grade) { · {{ l('Khối', 'Grade') }} {{ applied?.grade }} }
                @if (applied?.homeroom) { · {{ applied?.homeroom }} }
                @if (result.canvasSyncUtc) {
                  <span class="mt-1 block text-xs font-normal text-[#6f6877]">{{ l('Đồng bộ Canvas lúc', 'Canvas synced at') }} {{ date(result.canvasSyncUtc) }}</span>
                }
                @if (result.completedAtUtc) {
                  <span class="mt-1 block text-xs font-normal text-[#6f6877]">{{ l('Tổng hợp lúc', 'Report built at') }} {{ date(result.completedAtUtc) }}</span>
                }
              </h3>
              <div class="overflow-auto"><table class="w-full text-left text-sm [&_td]:px-4 [&_td]:py-3 [&_th]:whitespace-nowrap [&_th]:px-4 [&_th]:py-3">
                <thead class="bg-[#f5f0f8]"><tr>
                  <th>{{ l('Mã HS', 'Student code') }}</th><th>{{ l('SIS_ID Học sinh', 'Student SIS_ID') }}</th>
                  <th>{{ l('Họ tên', 'Name') }}</th>
                  <th>{{ l('Khối', 'Grade') }}</th><th>{{ l('Lớp', 'Class') }}</th><th>{{ l('Môn học', 'Subject') }}</th>
                  <th>{{ l('Mã lớp Canvas', 'Canvas course code') }}</th>
                  @for (column of result.courseworkColumns; track column) { <th>{{ column }}</th> }
                  <th>HS2 {{ l('(GHK)', '(Midterm)') }}</th><th>HS3 {{ l('(CHK)', '(Final)') }}</th>
                  <th>{{ l('ĐTB', 'Average') }} {{ applied?.term?.toUpperCase() }}</th>
                </tr></thead>
                <tbody class="divide-y divide-[#eee8f1]">
                  @for (row of result.items; track row) {
                    <tr><td>{{ row.studentCode }}</td><td>{{ row.sisId || '—' }}</td><td class="whitespace-nowrap">{{ row.name }}</td>
                      <td>{{ row.grade ?? '—' }}</td><td>{{ row.homeroom ?? '—' }}</td><td>{{ row.subject }}</td>
                      <td>{{ row.canvasCourseCode || '—' }}</td>
                      @for (column of result.courseworkColumns; track column) {
                        <td>{{ row.coursework[column]?.toFixed(1) ?? '—' }}</td>
                      }
                      <td>{{ row.hs2?.toFixed(1) ?? '—' }}</td><td>{{ row.hs3?.toFixed(1) ?? '—' }}</td>
                      <td class="bg-purple-50 font-semibold">{{ row.average?.toFixed(1) ?? '—' }}</td></tr>
                  } @empty { <tr><td [attr.colspan]="10 + result.courseworkColumns.length" class="text-center">{{ l('Không có dữ liệu phù hợp.', 'No matching data.') }}</td></tr> }
                </tbody>
              </table></div>
            </div>
          }
          @if (data(); as result) {
            <div class="grid gap-3 sm:grid-cols-5">@for (card of summaryCards(result); track card.label) { <div class="rounded-xl border border-[#e5dce9] bg-white p-4"><p class="text-sm text-[#817589]">{{ card.label }}</p><p class="mt-2 text-2xl font-semibold">{{ card.value }}</p></div> }</div>
            <div class="overflow-hidden rounded-xl border border-[#e5dce9] bg-white"><div class="overflow-auto"><table class="w-full min-w-[1250px] text-left text-sm"><thead class="bg-[#f5f0f8]"><tr>@for (heading of headings(); track heading) { <th class="px-4 py-3">{{ heading }}</th> }</tr></thead>
              <tbody class="divide-y divide-[#eee8f1]">@for (row of result.items; track row.id) {
                <tr><td class="px-4 py-3"><a class="font-semibold text-[#66358b]" [routerLink]="['/students', row.studentId]" [queryParams]="{ section: 'learning' }">{{ row.name }}</a><span class="block text-xs text-[#817589]">{{ row.studentCode }}</span></td><td class="px-4 py-3">{{ row.grade || '—' }} / {{ row.homeroom || '—' }}</td><td class="max-w-xs px-4 py-3">{{ row.courseName }}</td><td class="max-w-xs px-4 py-3">{{ row.assignment }}</td><td class="px-4 py-3">{{ row.assignmentGroup || '—' }}</td><td class="px-4 py-3 font-semibold">{{ row.score ?? '—' }} / {{ row.pointsPossible ?? '—' }}@if (row.letter) { <span class="block text-xs">{{ row.letter }}</span> }</td><td class="px-4 py-3">{{ rowStatus(row) }}</td><td class="whitespace-nowrap px-4 py-3">{{ date(row.dueAt) }}</td><td class="whitespace-nowrap px-4 py-3">{{ date(row.submittedAt) }}</td></tr>
              } @empty { <tr><td colspan="9" class="p-8 text-center text-[#817589]">{{ l('Không có dữ liệu phù hợp.', 'No matching data.') }}</td></tr> }</tbody></table></div>
            </div>
          }
          @if (semesterData() || data(); as result) {
              <div class="flex justify-between border-t p-5 text-sm"><button [disabled]="result.page <= 1 || loading()" (click)="run(result.page - 1, true)">{{ l('Trước', 'Previous') }}</button><span>{{ result.totalCount }} · {{ result.page }} / {{ pages(result) }}</span><button [disabled]="result.page >= pages(result) || loading()" (click)="run(result.page + 1, true)">{{ l('Sau', 'Next') }}</button></div>
          }
        }
      </div>
    </section>
  `,
  styles: [`
    .grade-tabs {
      display: flex;
      border-bottom: 1px solid #ded7e4;
    }
    .grade-tabs button {
      flex: 0 1 auto;
      min-height: 46px;
      padding: 10px 20px;
      font-size: 0.9375rem;
      line-height: 1.35;
      font-weight: 500;
      color: #6f6877;
      transition: background-color 150ms, color 150ms;
    }
    .grade-tabs button:hover {
      color: #32124f;
      background: #f5eff9;
    }
    .grade-tabs button:focus-visible {
      outline: 2px solid #b78a18;
      outline-offset: -4px;
    }
    .grade-tabs button[aria-selected="true"] { font-weight: 650; }
    .source-tabs {
      gap: 4px;
      border-color: #32124f;
    }
    .source-tabs button { border-radius: 10px 10px 0 0; }
    .source-tabs button[aria-selected="true"] {
      background: #32124f;
      color: white;
    }
    .view-tabs { padding: 0 12px; }
    .view-tabs button {
      position: relative;
      min-height: 52px;
      padding-inline: 16px;
      border-radius: 8px 8px 0 0;
    }
    .view-tabs button[aria-selected="true"] { color: #55247e; }
    .view-tabs button[aria-selected="true"]::after {
      content: '';
      position: absolute;
      inset: auto 10px -1px;
      height: 3px;
      border-radius: 3px 3px 0 0;
      background: currentColor;
    }
    @media (max-width: 540px) {
      .grade-tabs { padding: 0; }
      .grade-tabs button { flex: 1 1 0; padding: 10px 6px; font-size: 0.875rem; text-wrap: balance; }
    }
  `],
})
export class SubjectGradebooksComponent implements OnInit {
  readonly semesterView = signal(false);
  readonly semesterData = signal<SemesterPage | null>(null);
  readonly subjectChoices = computed(() => (this.options()?.subjects ?? []).map(s => ({value: s.id, label: s.name})));
  readonly primary = signal(false);
  private readonly http = inject(HttpClient); private readonly base = inject(BASE_PATH) + '/api/subject-gradebooks';
  private readonly language = inject(LanguageService); private readonly excel = inject(ReportExcelExportService);
  readonly options = signal<Options | null>(null); readonly assignments = signal<Assignment[]>([]); readonly data = signal<Page | null>(null);
  readonly loading = signal(false); readonly exporting = signal(false); readonly savingMaster = signal(false); readonly error = signal(''); readonly manage = signal(false);
  readonly masterCourses = signal<number[]>([]);
  readonly allGrades = Array.from({length: 12}, (_, index) => String(index + 1));
  readonly categories = ['all', 'HS1', 'HS1.1', 'HS1.2', 'HS1.3', 'HS1.4', 'HS1.5', 'HS2', 'HS3', 'GPA'];
  readonly statuses = ['all', 'submitted', 'missing', 'late', 'unsubmitted', 'excused'];
  readonly months = [9, 10, 11, 12, 1, 2, 3, 4, 5, 6, 7, 8];
  readonly years = computed(() => [...new Set([this.query.academicYear, ...(this.options()?.academicYears ?? [])])].sort().reverse());
  readonly gradebookChoices = computed<SearchableSelectOption[]>(() => [
    ...(this.options()?.masterClasses ?? []).map(master => ({
      value: 'master:' + master.id, label: master.name,
      detail: 'Master Class · ' + this.l('Khối ', 'Grade ') + master.grade,
    })),
    ...(this.options()?.courses ?? []).map(course => ({
      value: 'course:' + course.id, label: course.name || String(course.id),
      detail: [this.l('Lớp Canvas', 'Canvas course'), course.enrollmentTermName].filter(Boolean).join(' · '),
    })),
  ]);
  gradebook = ''; assignmentSearch = ''; masterName = ''; masterGrade = ''; editMasterId: number | null = null;
  applied: Query | null = null; private generation = 0; private assignmentGeneration = 0; private assignmentTimer?: ReturnType<typeof setTimeout>;
  query: Query = { academicYear: this.currentYear(), term: 'all', courseId: null, masterClassId: null, subjectIds: [], allSubjects: true, assignmentId: null, grade: '', homeroom: '', assessmentCategory: 'all', status: 'all', month: null, weekStart: null };
  ngOnInit(): void { this.loadOptions(); }
  l(vi: string, en: string): string { return this.language.language() === 'vi' ? vi : en; }
  private currentYear(): string { const now = new Date(); const year = now.getMonth() >= 8 ? now.getFullYear() : now.getFullYear() - 1; return `${year}-${year+1}`; }
  loadOptions(): void { this.http.get<Options>(`${this.base}/options`).subscribe({ next: data => { this.options.set(data); }, error: () => this.error.set(this.l('Không tải được danh mục sổ điểm.', 'Unable to load gradebook options.')) }); }
  readonly grades = computed(() => [...new Set((this.options()?.cohorts ?? []).map(cohort => cohort.grade).filter((grade): grade is string => !!grade))].sort((a,b) => Number(a)-Number(b)));
  private readonly classesByGrade = computed(() => {
    const cohorts = this.options()?.cohorts ?? [];
    const groups = new Map<string, Set<string>>();
    for (const {grade, homeroom} of cohorts) {
      for (const key of grade ? ['', grade] : ['']) {
        if (!groups.has(key)) groups.set(key, new Set());
        groups.get(key)!.add(homeroom);
      }
    }
    return new Map([...groups].map(([key, values]) => [key, [...values].sort()] as const));
  });
  homerooms(): string[] { return this.classesByGrade().get(this.query.grade) ?? []; }
  weeks() { return activityWeeks(this.query.academicYear, this.query.month); }
  monthLabel(month: number): string { const year = Number(this.query.academicYear.slice(0,4)) + (month < 9 ? 1 : 0); return `${String(month).padStart(2, '0')}/${year}`; }
  periodChanged(): void { this.query.month = null; this.query.weekStart = null; }
  selectGradebook(value: string): void {
    if (value) {
      this.query.subjectIds = [];
      this.query.allSubjects = true;
    }
    this.assignmentPending.set(false);
    this.gradebook = value; this.query.courseId = value.startsWith('course:') ? Number(value.slice(7)) : null;
    this.query.masterClassId = value.startsWith('master:') ? Number(value.slice(7)) : null;
    this.query.assignmentId = null; this.assignmentSearch = ''; this.assignments.set([]);
    clearTimeout(this.assignmentTimer);
    this.assignmentGeneration++;
    if (value) this.loadAssignments();
  }
  readonly assignmentPending = signal(false);
  ensureAssignments(): void {
    if (!this.assignmentPending() && !this.assignments().length) this.loadAssignments();
  }
  searchAssignments(): void {
    this.query.assignmentId = null;
    this.assignments.set([]);
    this.assignmentGeneration++;
    this.assignmentPending.set(true);
    clearTimeout(this.assignmentTimer);
    this.assignmentTimer = setTimeout(() => this.loadAssignments(), 250);
  }
  loadAssignments(): void {
    const generation = ++this.assignmentGeneration;
    this.assignmentPending.set(true);
    let params = new HttpParams().set('search', this.assignmentSearch);
    for (const id of this.query.subjectIds) params = params.append('subjectIds', id);
    if (this.query.courseId) params = params.set('courseId', this.query.courseId);
    if (this.query.masterClassId) params = params.set('masterClassId', this.query.masterClassId);
    this.http.get<Assignment[]>(`${this.base}/assignments`, { params }).subscribe({
      next: data => {
        if (generation !== this.assignmentGeneration) return;
        this.assignmentPending.set(false);
        this.assignments.set(data);
      },
      error: () => {
        if (generation !== this.assignmentGeneration) return;
        this.assignmentPending.set(false);
        this.error.set(this.l('Không tải được danh sách bài tập.', 'Unable to load assignments.'));
      }
    });
  }
  navigateTabs(event: KeyboardEvent, first: HTMLButtonElement, last: HTMLButtonElement): void {
    let target: HTMLButtonElement;
    switch (event.key) {
      case 'Home': target = first; break;
      case 'End': target = last; break;
      case 'ArrowLeft':
      case 'ArrowRight': target = event.target === first ? last : first; break;
      default: return;
    }
    event.preventDefault();
    target.focus();
    target.click();
  }

  switchView(semester: boolean): void {
    if (this.semesterView() === semester) return;
    this.generation++;
    this.loading.set(false);
    this.error.set('');
    this.applied = null;
    this.data.set(null);
    this.semesterData.set(null);
    this.semesterView.set(semester);
    if (semester && this.query.term === 'all') this.query.term = 'hk1';
  }

  selectSubjects(values: Array<string | number>): void {
    this.query.subjectIds = values.map(Number);
    this.query.allSubjects = values.length === 0;
    this.selectGradebook('');
  }

  subjectNames(query: Query | null): string {
    return this.options()?.subjects.filter(s => query?.subjectIds.includes(s.id)).map(s => s.name).join(', ')
      || this.l('Tất cả môn', 'All subjects');
  }

  run(page: number, useApplied = false): void {
    const query = useApplied ? this.applied : {...this.query, assignmentSearch: this.assignmentSearch.trim(), subjectIds: [...this.query.subjectIds]};
    if (!query) return;
    const generation = ++this.generation;
    this.loading.set(true);
    this.error.set('');
    const semester = this.semesterView();
    const endpoint = semester ? 'semester' : 'run';
    const filters = semester ? this.semesterFilters(query, useApplied) : query;
    this.http.post<Page | SemesterPage>(`${this.base}/${endpoint}`, {...filters, page, pageSize: 20}).subscribe({
      next: result => {
        if (generation !== this.generation) return;
        // Frontend and API deploy independently. Older reports return arrays of assignment marks.
        if (!('summary' in result) && (!Array.isArray(result.courseworkColumns) || result.items.some(row =>
          !('coursework' in row) || !('sisId' in row) || !('canvasCourseCode' in row) || Array.isArray(row.hs2) || Array.isArray(row.hs3)))) {
          this.semesterData.set(null);
          this.applied = null;
          this.loading.set(false);
          this.error.set(this.l(
            'Máy chủ đang trả về bảng điểm phiên bản cũ, thiếu cột điểm quá trình. Vui lòng liên hệ quản trị viên để cập nhật máy chủ.',
            'The server returned an older grade report without coursework columns. Please contact an administrator to update the API.'
          ));
          return;
        }
        this.applied = 'summary' in result ? {...query, snapshotId: result.snapshotId} : query;
        if ('summary' in result) this.data.set(result);
        else this.semesterData.set(result);
        this.loading.set(false);
      },
      error: (failure: {status: number}) => {
        if (generation !== this.generation) return;
        this.data.set(null);
        this.semesterData.set(null);
        this.applied = null;
        this.loading.set(false);
        if (failure.status === 503) {
          this.error.set(this.l('Sổ điểm đang được chuẩn bị. Vui lòng thử lại sau khi đồng bộ xong.',
            'Gradebooks are being prepared. Please retry after the sync completes.'));
        } else if (failure.status === 409) {
          this.error.set(this.snapshotChanged());
        } else {
          this.error.set(this.l('Không tải được sổ điểm. Vui lòng thử lại.', 'Unable to load the gradebook. Please retry.'));
        }
      }
    });
  }

  private snapshotChanged(): string {
    return this.l('Dữ liệu đã được cập nhật. Vui lòng chạy lại báo cáo trước khi tiếp tục.',
      'Grades changed. Run the report again before continuing.');
  }

  private semesterFilters(query: Query, reuseSnapshot = true) {
    const {academicYear, term, subjectIds, allSubjects, grade, homeroom} = query;
    return {academicYear, term, subjectIds, allSubjects, grade, homeroom,
      snapshotId: reuseSnapshot ? this.semesterData()?.snapshotId : undefined,
      reportVersion: reuseSnapshot ? this.semesterData()?.reportVersion : undefined};
  }

  pages(result: Page | SemesterPage): number { return Math.max(1, Math.ceil(result.totalCount / result.pageSize)); }
  statusLabel(status: string): string { const labels: Record<string, [string, string]> = {all: ['Tất cả', 'All'], submitted: ['Đã nộp', 'Submitted'], missing: ['Thiếu', 'Missing'], late: ['Trễ', 'Late'], unsubmitted: ['Chưa nộp / chưa được đánh dấu thiếu', 'Unsubmitted / not flagged missing'], excused: ['Miễn', 'Excused']}; const value = labels[status] ?? [status, status]; return this.l(...value); }
  rowStatus(row: Row): string { return this.statusLabel(row.excused ? 'excused' : row.missing ? 'missing' : row.late ? 'late' : row.submittedAt || ['submitted','graded','pending_review'].includes(row.workflowState ?? '') ? 'submitted' : 'unsubmitted'); }
  date(value: string | null): string { if (!value) return '—'; return new Date(value.endsWith('Z') || /[+-]\d\d:\d\d$/.test(value) ? value : value + 'Z').toLocaleString(this.language.language() === 'vi' ? 'vi-VN' : 'en-GB', {timeZone: 'Asia/Ho_Chi_Minh'}); }
  headings(): string[] { return [this.l('Học sinh', 'Student'), this.l('Khối / lớp', 'Grade / class'), this.l('Lớp Canvas', 'Canvas course'), this.l('Bài tập', 'Assignment'), this.l('Đầu điểm', 'Assessment group'), this.l('Điểm', 'Mark'), this.l('Trạng thái', 'Status'), this.l('Hạn nộp', 'Due'), this.l('Ngày nộp', 'Submitted')]; }
  summaryCards(result: Page) { return [{label: this.l('Bài tập / học sinh', 'Student assignments'), value: result.summary.total}, {label: this.statusLabel('submitted'), value: result.summary.submitted}, {label: this.statusLabel('missing'), value: result.summary.missing}, {label: this.statusLabel('late'), value: result.summary.late}, {label: this.statusLabel('excused'), value: result.summary.excused}]; }
  masterCourseChoices(): Course[] { return (this.options()?.courses ?? []).filter(course => !!this.masterGrade && (!course.grade || course.grade === this.masterGrade)); }
  toggleMasterCourse(id: number): void { this.masterCourses.update(ids => ids.includes(id) ? ids.filter(value => value !== id) : [...ids, id]); }
  editMaster(id: number | null): void { const master = this.options()?.masterClasses.find(item => item.id === id); this.editMasterId = id; this.masterName = master?.name ?? ''; this.masterGrade = master?.grade ?? ''; this.masterCourses.set(master?.courseIds ?? []); }
  saveMaster(): void {
    if (this.savingMaster() || !this.masterName.trim() || !this.masterGrade || !this.masterCourses().length) return;
    this.savingMaster.set(true); this.error.set('');
    const payload = {name: this.masterName.trim(), gradeLevel: this.masterGrade, courseIds: this.masterCourses()};
    const request = this.editMasterId === null ? this.http.post<Master>(`${this.base}/master-classes`, payload) : this.http.put<Master>(`${this.base}/master-classes/${this.editMasterId}`, payload);
    request.subscribe({next: master => { this.savingMaster.set(false); this.manage.set(false); this.options.update(options => options ? {...options, masterClasses: [...options.masterClasses.filter(item => item.id !== master.id), master]} : options); this.selectGradebook('master:' + master.id); this.query.grade = master.grade; }, error: () => { this.savingMaster.set(false); this.error.set(this.l('Không lưu được Master Class. Kiểm tra khối và các lớp đã chọn.', 'Unable to save Master Class. Check the grade and selected courses.')); } });
  }
  async exportExcel(): Promise<void> {
    if (!this.applied || this.exporting()) return;
    const query = {...this.applied};
    const semester = this.semesterView();
    this.exporting.set(true);
    this.error.set('');
    try {
      if (semester) {
        const blob = await firstValueFrom(this.http.post(`${this.base}/semester?export=true`,
          this.semesterFilters(query), {responseType: 'blob'}));
        const link = document.createElement('a');
        const url = URL.createObjectURL(blob);
        link.href = url;
        link.download = `Bang-diem-${query.academicYear}-${query.term.toUpperCase()}.xlsx`;
        try { link.click(); }
        finally { setTimeout(() => URL.revokeObjectURL(url), 30000); }
        return;
      }
      const rows = await this.excel.collectPages<Row>(async (page, pageSize) => { const result = await firstValueFrom(this.http.post<Page>(`${this.base}/run`, {...query, page, pageSize})); return {...result, totalPages: Math.ceil(result.totalCount / result.pageSize)}; });
      const headings = this.headings();
      await this.excel.download<Row>({fileName: 'subject-gradebook-' + query.academicYear, title: this.l('Sổ điểm bộ môn', 'Subject gradebook'), period: query.academicYear + ' · ' + query.term,
        filters: [[this.l('Môn học', 'Subject'), this.subjectNames(query)], ['Master Class', this.options()?.masterClasses.find(item => item.id === query.masterClassId)?.name ?? '—'], [headings[2], this.options()?.courses.find(item => item.id === query.courseId)?.name ?? this.l('Tất cả', 'All')], [this.l('Khối', 'Grade'), query.grade || this.l('Tất cả', 'All')], [this.l('Lớp', 'Class'), query.homeroom || this.l('Tất cả', 'All')], [headings[4], query.assessmentCategory], [this.l('Bài tập', 'Assignment'), this.assignments().find(item => item.id === query.assignmentId)?.name ?? (query.assignmentId ? String(query.assignmentId) : query.assignmentSearch || this.l('Tất cả', 'All'))], [headings[6], this.statusLabel(query.status)], [this.l('Tháng / tuần', 'Month / week'), [query.month ? this.monthForYear(query.month, query.academicYear) : '', query.weekStart ?? ''].filter(Boolean).join(' · ') || this.l('Tất cả', 'All')]],
        columns: [{header: headings[0], value: row => row.name}, {header: this.l('Mã HS', 'Student code'), value: row => row.studentCode}, {header: headings[1], value: row => [row.grade, row.homeroom].filter(Boolean).join(' / ')}, {header: headings[2], value: row => row.courseName}, {header: headings[3], value: row => row.assignment}, {header: headings[4], value: row => row.assignmentGroup}, {header: headings[5], value: row => row.score, format: 'decimal'}, {header: this.l('Điểm tối đa', 'Possible points'), value: row => row.pointsPossible, format: 'decimal'}, {header: this.l('Điểm chữ', 'Letter mark'), value: row => row.letter}, {header: headings[6], value: row => this.rowStatus(row)}, {header: headings[7], value: row => this.date(row.dueAt)}, {header: headings[8], value: row => this.date(row.submittedAt)}], rows});
    } catch (failure) {
      if (failure instanceof HttpErrorResponse && failure.status === 409) {
        this.error.set(this.snapshotChanged());
        return;
      }
      this.error.set(semester ? this.l('Không xuất được bảng điểm học kỳ. Vui lòng thử lại.', 'Unable to export semester grades. Please retry.') : this.l('Không xuất được Excel. Giới hạn 25.000 dòng. Hãy thu hẹp bộ lọc hoặc thử lại.', 'Unable to export Excel. Limit: 25,000 rows. Narrow the filters or retry.')); }
    finally { this.exporting.set(false); }
  }
  private monthForYear(month: number, year: string): string { return `${month}/${Number(year.slice(0,4)) + (month < 9 ? 1 : 0)}`; }
}
