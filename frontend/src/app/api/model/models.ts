export interface LoginDto {
  username: string;
  password: string;
}

export interface ChangePasswordDto {
  currentPassword: string;
  newPassword: string;
  confirmPassword: string;
}

export interface AuthResponseDto {
  token: string;
  role: string;
  username: string;
  fullName: string;
  userId: string;
  access: UserAccessCapabilitiesDto;
}

export interface CurrentUserDto {
  role: string;
  username: string;
  fullName: string;
  userId: string;
  access: UserAccessCapabilitiesDto;
}

export interface UserAccessCapabilitiesDto {
  canAccessCareerGuidance?: boolean;
  restrictsSubjects?: boolean;
  subjectKeys?: string[];
  isTeacher: boolean;
  hasAll: boolean;
  canAccessAcademic: boolean;
  canAccessHealth: boolean;
  canAccessMentalHealth?: boolean;
  canAccessBehaviour?: boolean;
  canAccessBus: boolean;
  canAccessMeals?: boolean;
  canAccessWorkspace: boolean;
  canAccessAtRisk: boolean;
  canAccessCommendations: boolean;
  canAccessSupport: boolean;
  canAccessForms: boolean;
  canManageForms: boolean;
  restrictsClasses: boolean;
  restrictsStudents: boolean;
  scopes: string[];
  homerooms: string[];
  schoolLevels: string[];
  gradeLevels: string[];
}

export interface MetricCardDto {
  label: string;
  value: string;
  delta: string;
}

export interface DashboardSummaryDto {
  metrics: MetricCardDto[];
}

export interface AdminUserDto {
  id: string;
  username: string;
  email?: string | null;
  fullName: string;
  role: string;
  createdAt: string;
  lastLoginAt?: string | null;
  microsoftSignInBlocked?: boolean;
  microsoftSignInStatus?: string | null;
  accessScopes: string[];
  homerooms: string[];
  schoolLevels: string[];
  gradeLevels: string[];
}

export interface AdminUserPageDto {
  items: AdminUserDto[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
}

export interface AdminUserOptionsDto {
  roles: string[];
  accessScopes: string[];
  homerooms: string[];
  schoolLevels: string[];
  gradeLevels: string[];
  microsoftSignInEnabled?: boolean;
}

export interface CreateAdminUserDto {
  username: string;
  password: string;
  fullName: string;
  email?: string | null;
  role: string;
  accessScopes: string[];
  homerooms: string[];
  schoolLevels: string[];
  gradeLevels: string[];
}

export interface UpdateAdminUserDto {
  fullName: string;
  email?: string | null;
  role: string;
  newPassword?: string | null;
  microsoftSignInBlocked?: boolean;
  accessScopes: string[];
  homerooms: string[];
  schoolLevels: string[];
  gradeLevels: string[];
}
