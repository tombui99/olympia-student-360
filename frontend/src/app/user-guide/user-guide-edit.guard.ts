import type { CanDeactivateFn } from '@angular/router';

export const userGuideEditGuard: CanDeactivateFn<{ canLeaveGuide(): boolean }> = component => component.canLeaveGuide();
