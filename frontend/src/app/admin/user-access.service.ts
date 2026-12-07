import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { BASE_PATH } from '../api/variables';

export interface TeacherAccessUser {
  subjectKeys?: string[];
  userId: string;
  username: string;
  email?: string | null;
  fullName: string;
  scopes: string[];
  homerooms: string[];
  schoolLevels: string[];
  gradeLevels?: string[];
}

export interface UserAccessManagement {
  availableSubjects?: SubjectAccessOption[];
  subjectOrganization?: SubjectOrganization;
  users: TeacherAccessUser[];
  availableScopes: string[];
  availableHomerooms: string[];
  availableSchoolLevels: string[];
  availableGradeLevels?: string[];
}

export interface SubjectAccessOption { key: string; name: string; }
export interface SubjectGroup { id: string; name: string; subjectKeys: string[]; }
export interface SubjectOrganization {
  revision: number;
  groups: SubjectGroup[];
  ungroupedSubjectKeys: string[];
}

@Injectable({ providedIn: 'root' })
export class UserAccessService {
  private readonly http = inject(HttpClient);
  private readonly basePath = inject(BASE_PATH);

  load(): Observable<UserAccessManagement> {
    return this.http.get<UserAccessManagement>(`${this.basePath}/api/user-access`);
  }

  saveSubjectOrganization(organization: SubjectOrganization): Observable<SubjectOrganization> {
    return this.http.put<SubjectOrganization>(`${this.basePath}/api/user-access/subject-organization`, organization);
  }

  update(userId: string, scopes: string[], homerooms: string[], schoolLevels: string[], gradeLevels: string[] = [], subjectKeys: string[] = []): Observable<TeacherAccessUser> {
    return this.http.put<TeacherAccessUser>(`${this.basePath}/api/user-access/${userId}`, {
      scopes,
      homerooms,
      schoolLevels,
      gradeLevels,
      subjectKeys,
    });
  }
}
