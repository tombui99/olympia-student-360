import { Routes } from '@angular/router';
import { authGuard } from './core/auth/auth.guard';
import { adminGuard } from './core/auth/auth.guard';
import { formManagerGuard } from './core/auth/auth.guard';
import { accessManagerGuard, schoolOverviewGuard, scopeGuard } from './core/auth/auth.guard';
import { transcriptEditGuard } from './transcripts/transcript-edit';
import { userGuideEditGuard } from './user-guide/user-guide-edit.guard';

export const routes: Routes = [
  {
    path: 'login',
    loadComponent: () => import('./auth/login/login.component').then((m) => m.LoginComponent),
  },
  {
    path: 'f/:publicId',
    loadComponent: () => import('./custom-forms/public-form.component').then((m) => m.PublicFormComponent),
  },
  {
    path: '',
    loadComponent: () =>
      import('./main-layout/main-layout.component').then((m) => m.MainLayoutComponent),
    canActivate: [authGuard],
    children: [
      {
        path: 'user-guide',
        loadComponent: () => import('./user-guide/user-guide.component').then(module => module.UserGuideComponent),
        canDeactivate: [userGuideEditGuard],
      },
      {
        path: 'dashboard',
        loadComponent: () =>
          import('./dashboard/dashboard.component').then((m) => m.DashboardComponent),
      },
      {
        path: 'school-overview',
        loadComponent: () => import('./school-overview/school-overview.component')
          .then((m) => m.SchoolOverviewComponent),
        canActivate: [schoolOverviewGuard],
      },
      {
        path: 'students',
        loadComponent: () =>
          import('./students/students.component').then((m) => m.StudentsComponent),
      },
      {
        path: 'at-risk',
        loadComponent: () =>
          import('./students/at-risk.component').then((m) => m.AtRiskComponent),
        canActivate: [scopeGuard],
        data: { access: 'atRisk' },
      },
      {
        path: 'commendations',
        loadComponent: () =>
          import('./students/commendations.component').then((m) => m.CommendationsComponent),
        canActivate: [scopeGuard],
        data: { access: 'commendations' },
      },
      {
        path: 'transcripts',
        loadComponent: () =>
          import('./transcripts/transcripts-layout.component').then((m) => m.TranscriptsLayoutComponent),
        canActivate: [scopeGuard],
        data: { access: 'academic' },
        children: [
          {
            path: '', pathMatch: 'full', redirectTo: 'student',
          },
          {
            path: 'summary',
            loadComponent: () =>
              import('./transcripts/transcripts.component').then((m) => m.TranscriptsComponent),
          },
          {
            path: 'sis-summary',
            loadComponent: () =>
              import('./transcripts/sis-transcript-summary.component').then((m) => m.SisTranscriptSummaryComponent),
          },
          {
            path: 'student',
            canDeactivate: [transcriptEditGuard],
            loadComponent: () =>
              import('./transcripts/student-transcript.component').then((m) => m.StudentTranscriptComponent),
          },
          {
            path: 'student/:studentId',
            canDeactivate: [transcriptEditGuard],
            loadComponent: () =>
              import('./transcripts/student-transcript.component').then((m) => m.StudentTranscriptComponent),
          },
          {
            path: 'sis',
            children: [
              {
                path: '',
                loadComponent: () =>
                  import('./transcripts/sis-transcript.component').then((m) => m.SisTranscriptComponent),
              },
              {
                path: ':studentId',
                loadComponent: () =>
                  import('./transcripts/sis-transcript.component').then((m) => m.SisTranscriptComponent),
              },
            ],
          },
          {
            path: ':academicYear/grades/:gradeLevel',
            loadComponent: () =>
              import('./transcripts/transcript-grade-detail.component').then((m) => m.TranscriptGradeDetailComponent),
          },
        ],
      },
      {
        path: 'health-visits',
        loadComponent: () => import('./module-records/module-records.component').then((m) => m.ModuleRecordsComponent),
        canActivate: [scopeGuard],
        data: { moduleId: 'student-health-visits', access: 'health' },
      },
      {
        path: 'behaviours',
        loadComponent: () => import('./module-records/module-records.component').then((m) => m.ModuleRecordsComponent),
        data: { moduleId: 'student-behaviours', access: 'behaviour' },
        canActivate: [scopeGuard],
      },
      {
        path: 'projects',
        loadComponent: () => import('./module-records/module-records.component').then((m) => m.ModuleRecordsComponent),
        data: { moduleId: 'student-projects', access: 'academic' },
        canActivate: [scopeGuard],
      },
      {
        path: 'subject-gradebooks',
        loadComponent: () => import('./reports/subject-gradebooks.component').then((m) => m.SubjectGradebooksComponent),
        canActivate: [scopeGuard],
        data: { access: 'academic' },
      },
      {
        path: 'bus-attendance',
        loadComponent: () => import('./module-records/bus-attendance-page.component').then((m) => m.BusAttendancePageComponent),
        data: { moduleId: 'student-bus-attendance', access: 'bus' },
        canActivate: [scopeGuard],
      },
      {
        path: 'mental-health',
        loadComponent: () => import('./module-records/module-records.component').then((m) => m.ModuleRecordsComponent),
        data: { moduleId: 'student-mental-health', access: 'mentalHealth' },
        canActivate: [scopeGuard],
      },
      {
        path: 'support-journey',
        loadComponent: () => import('./support-actions/support-actions.component').then((m) => m.SupportActionsComponent),
        canActivate: [scopeGuard],
        data: { access: 'support' },
      },
      {
        path: 'career-guidance',
        loadComponent: () => import('./career-guidance/career-guidance.component').then((m) => m.CareerGuidanceComponent),
        canActivate: [scopeGuard],
        data: { access: 'career' },
      },
      {
        path: 'students/:studentId',
        loadComponent: () =>
          import('./students/student-profile.component').then((m) => m.StudentProfileComponent),
      },
      {
        path: 'students/:studentId/digest',
        loadComponent: () =>
          import('./students/student-digest.component').then((m) => m.StudentDigestComponent),
        canActivate: [scopeGuard],
        data: { access: 'academic' },
      },
      {
        path: 'workspace',
        loadComponent: () =>
          import('./workspace/workspace.component').then((m) => m.WorkspaceComponent),
        canActivate: [scopeGuard],
        data: { access: 'workspace' },
      },
      {
        path: 'workspace/:workspaceId',
        loadComponent: () =>
          import('./workspace/workspace-detail.component').then((m) => m.WorkspaceDetailComponent),
        canActivate: [scopeGuard],
        data: { access: 'workspace' },
      },
      {
        path: 'reports',
        loadComponent: () =>
          import('./reports/static-reports.component').then((m) => m.StaticReportsComponent),
      },
      {
        path: 'forms/new',
        loadComponent: () => import('./custom-forms/form-builder.component').then((m) => m.FormBuilderComponent),
        canActivate: [formManagerGuard],
      },
      {
        path: 'forms/:id/responses',
        loadComponent: () => import('./custom-forms/form-responses.component').then((m) => m.FormResponsesComponent),
        canActivate: [formManagerGuard],
      },
      {
        path: 'forms/:id',
        loadComponent: () => import('./custom-forms/form-builder.component').then((m) => m.FormBuilderComponent),
        canActivate: [formManagerGuard],
      },
      {
        path: 'forms',
        loadComponent: () => import('./custom-forms/custom-forms.component').then((m) => m.CustomFormsComponent),
        canActivate: [scopeGuard],
        data: { access: 'forms' },
      },
      {
        path: 'account/change-password',
        loadComponent: () =>
          import('./account/change-password.component').then((m) => m.ChangePasswordComponent),
      },
      {
        path: 'admin/accounts',
        loadComponent: () =>
          import('./admin/account-management.component').then((m) => m.AccountManagementComponent),
        canActivate: [adminGuard],
      },
      {
        path: 'admin/sync-history',
        loadComponent: () =>
          import('./admin/sync-history.component').then((m) => m.SyncHistoryComponent),
        canActivate: [adminGuard],
      },
      {
        path: 'admin/user-access',
        loadComponent: () => import('./admin/user-access-management.component')
          .then((m) => m.UserAccessManagementComponent),
        canActivate: [accessManagerGuard],
      },
      { path: '', redirectTo: 'dashboard', pathMatch: 'full' },
    ],
  },
  { path: '**', redirectTo: 'dashboard' },
];
