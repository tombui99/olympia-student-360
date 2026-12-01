import { Component, signal } from '@angular/core';
import { SisBusLogComponent } from '../students/sis-bus-log.component';
import { ModuleRecordsComponent } from './module-records.component';
import { LanguageService } from '../core/language/language.service';

@Component({
  selector: 'app-bus-attendance-page', imports: [SisBusLogComponent, ModuleRecordsComponent],
  template: `<section class="space-y-5"><nav class="flex gap-2" [attr.aria-label]="language.t('nav.busAttendance')">
    <button class="rounded-md border bg-white px-4 py-2 text-sm font-semibold text-[#32124f]" [class.ring-2]="!exceptions()" (click)="exceptions.set(false)">{{ language.language() === 'vi' ? 'Nhật ký SIS' : 'SIS trip logs' }}</button>
    <button class="rounded-md border bg-white px-4 py-2 text-sm font-semibold text-[#32124f]" [class.ring-2]="exceptions()" (click)="exceptions.set(true)">{{ language.language() === 'vi' ? 'Vi phạm / ghi nhận thủ công' : 'Exceptions / manual records' }}</button>
    </nav>@if (exceptions()) { <app-module-records /> } @else { <app-sis-bus-log /> }</section>`,
})
export class BusAttendancePageComponent {
  readonly exceptions = signal(false);
  constructor(readonly language: LanguageService) {}
}
