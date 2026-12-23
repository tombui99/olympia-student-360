import { DecimalPipe, NgTemplateOutlet, PercentPipe } from '@angular/common';
import { httpResource } from '@angular/common/http';
import { Component, ElementRef, computed, effect, inject, linkedSignal, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute, Router, RouterLink } from '@angular/router';
import { FontAwesomeModule } from '@fortawesome/angular-fontawesome';
import {
  faBus, faClipboardCheck, faGraduationCap, faHandHoldingHeart, faKitMedical,
  faShieldHalved, faTriangleExclamation, faUsers,
} from '@fortawesome/free-solid-svg-icons';
import { BASE_PATH } from '../api/variables';
import { LanguageService } from '../core/language/language.service';
import { formatSyncDate } from '../dashboard/sync-date';

interface Rate { numerator: number; denominator: number }
interface Attainment { source: 'sis' | 'canvas'; level: string; rate: Rate }
interface Measures {
  enrolled: number | null;
  attainment: Attainment[];
  onTime: Rate | null;
  flagged: number | null;
  support: Rate | null;
  safety: number | null;
}
interface SubjectRow {
  grade: string;
  key: string;
  name: string;
  source: Attainment['source'];
  attainment: Rate | null;
  onTime: Rate | null;
}
interface Clinic {
  visits: number;
  students: number;
  injuries: number;
  byGrade: { grade: string; visits: number; injuries: number }[];
}
interface Transport {
  trips: {
    totalTrips: number;
    distinctStudents: number;
    pickUps: number;
    dropOffs: number;
    distribution: { label: string | null; code: string | null; trips: number; students: number }[];
  } | null;
  exceptions: number | null;
}
interface Operations { clinic: Clinic | null; transport: Transport }
interface Overview {
  year: string;
  term: string;
  years: string[];
  canvasBenchmark: number;
  primaryBenchmark: number;
  canvasAsOf: string | null;
  sisAsOf: string | null;
  riskAsOf: string | null;
  headlines: Measures;
  grades: { grade: string; measures: Measures }[];
  subjects: SubjectRow[];
  levels: { level: string; enrolled: number | null; attainment: Attainment[]; onTime: Rate | null }[];
}
interface OverviewDetail {
  homerooms: {
    homeroom: string; enrolled: number | null; attainment: Attainment[];
    onTime: Rate | null; flagged: number | null; withSupport: number | null;
  }[];
  students: { id: number; name: string; homeroom: string; risk: 'High' | 'Medium'; withSupport: boolean }[];
  studentTotal: number;
  studentPage: number;
  studentPageSize: number;
}
interface DetailSelection { grade: string; year: string; term: string; subject?: SubjectRow }

@Component({
  selector: 'app-school-overview',
  imports: [DecimalPipe, PercentPipe, NgTemplateOutlet, RouterLink, FontAwesomeModule],
  templateUrl: './school-overview.component.html',
  styleUrl: './school-overview.component.css',
})
export class SchoolOverviewComponent {
  private readonly route = inject(ActivatedRoute);
  private readonly router = inject(Router);
  private readonly language = inject(LanguageService);
  private readonly numberLocale = computed(() => this.language.language() === 'vi' ? 'vi-VN' : 'en-GB');
  private readonly resultNumber = computed(() => new Intl.NumberFormat(this.numberLocale()));
  private readonly resultPercent = computed(() => new Intl.NumberFormat(this.numberLocale(), {
    style: 'percent', maximumFractionDigits: 1,
  }));
  private readonly api = `${inject(BASE_PATH)}/api/reports/school-overview`;
  private readonly query = toSignal(this.route.queryParamMap, { initialValue: this.route.snapshot.queryParamMap });
  private readonly detailDialog = viewChild<ElementRef<HTMLDialogElement>>('detailDialog');
  protected readonly selectedYear = computed(() => {
    const year = this.query().get('year');
    return year && /^\d{4}-\d{4}$/.test(year) ? year : null;
  });
  protected readonly selectedTerm = computed(() => {
    const term = this.query().get('term');
    return term === 'hk1' || term === 'hk2' ? term : 'all';
  });
  protected readonly isBoard = computed(() => this.query().get('view') === 'bod');
  protected readonly summary = httpResource<Overview>(() => {
    const year = this.selectedYear();
    return {
      url: this.api,
      params: {
        view: this.isBoard() ? 'bod' : 'school', term: this.selectedTerm(), includeOperations: false,
        ...(year ? { year } : {}),
      },
    };
  });
  protected readonly operations = httpResource<Operations>(() => {
    if (!this.summary.hasValue()) return undefined;
    const { year, term } = this.summary.value();
    return {
      url: `${this.api}/operations`,
      params: { year, term, view: this.isBoard() ? 'bod' : 'school' },
    };
  });
  protected readonly selection = signal<DetailSelection | null>(null);
  protected readonly pageSize = 20;
  protected readonly studentPage = signal(1);
  protected readonly details = httpResource<OverviewDetail>(() => {
    const selection = this.selection();
    if (!selection || this.isBoard()) return undefined;
    return {
      url: `${this.api}/detail`,
      params: {
        year: selection.year, term: selection.term, grade: selection.grade,
        ...(selection.subject ? { subject: selection.subject.key } : {}),
        studentPage: this.studentPage(), studentPageSize: this.pageSize,
      },
    };
  });
  protected readonly subjectGrade = signal('all');
  private readonly filteredSubjects = computed(() => {
    const rows = this.summary.hasValue() ? this.summary.value().subjects : [];
    const grade = this.subjectGrade();
    return rows.filter(row => grade === 'all' || row.grade === grade);
  });
  protected readonly subjectGrades = computed(() => this.summary.hasValue()
    ? [...new Set(this.summary.value().subjects.map(row => row.grade))] : []);
  protected readonly subjectPage = linkedSignal({ source: this.filteredSubjects, computation: () => 1 });
  protected readonly subjectTotal = computed(() => this.filteredSubjects().length);
  protected readonly subjectRows = computed(() => {
    const offset = (this.subjectPage() - 1) * this.pageSize;
    return this.filteredSubjects().slice(offset, offset + this.pageSize);
  });
  protected readonly icons = {
    enrolled: faUsers, attainment: faGraduationCap, onTime: faClipboardCheck,
    flagged: faTriangleExclamation, support: faHandHoldingHeart, safety: faShieldHalved,
    clinic: faKitMedical, bus: faBus,
  };

  constructor() {
    effect(() => {
      const detail = this.selection();
      if (detail && (this.isBoard() || (this.selectedYear() ?? detail.year) !== detail.year
        || this.selectedTerm() !== detail.term)) {
        this.closeDetail();
      }
    });
  }

  protected t(key: string): string {
    return this.language.t(`schoolOverview.${key}`);
  }

  protected gradeLabel(grade: string): string {
    return grade === '—' ? this.t('unassigned') : `${this.t('grade')} ${grade}`;
  }

  protected sourceLabel(source: Attainment['source']): string {
    return source === 'sis' ? 'SchoolOnline' : 'Canvas';
  }

  protected attainmentCount(rate: Rate, source: Attainment['source']): string {
    const numbers = this.resultNumber();
    return this.t(source === 'sis' ? 'primaryResultsCount' : 'canvasResultsCount')
      .replace('{met}', numbers.format(rate.numerator))
      .replace('{total}', numbers.format(rate.denominator));
  }

  protected attainmentPercent(rate: Rate): string {
    return this.resultPercent().format(rate.numerator / rate.denominator);
  }

  protected attainmentRule(source: Attainment['source'], threshold: number): string {
    return this.t(source === 'sis' ? 'primaryBenchmark' : 'canvasBenchmark')
      .replace('{threshold}', this.resultNumber().format(threshold));
  }

  protected busRouteLabel(route: { label: string | null; code: string | null }): string {
    return [route.code, route.label].filter(Boolean).join(' · ') || this.t('unassignedRoute');
  }

  protected formatTimestamp(value: string | null): string {
    return value ? formatSyncDate(value, this.language.language()) : '—';
  }

  protected changePeriod(key: 'year' | 'term', value: string): void {
    this.closeDetail();
    this.subjectGrade.set('all');
    void this.router.navigate([], {
      relativeTo: this.route, queryParams: { [key]: value === 'all' ? null : value },
      queryParamsHandling: 'merge',
    });
  }

  protected openDetail(grade: string, subject?: SubjectRow): void {
    const dialog = this.detailDialog()?.nativeElement;
    if (!dialog || this.isBoard() || !this.summary.hasValue()) return;
    const { year, term } = this.summary.value();
    this.studentPage.set(1);
    this.selection.set({ grade, year, term, subject });
    if (!dialog.open) dialog.showModal();
  }

  protected closeDetail(): void {
    this.detailDialog()?.nativeElement.close();
    this.selection.set(null);
  }
}
