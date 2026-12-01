import { provideHttpClient } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { describe, expect, it } from 'vitest';
import { AuthPage } from './auth';

describe('AuthPage', () => {
  it('requires an email on registration and asks for the password after verification', async () => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideRouter([{ path: 'auth/:mode', component: AuthPage }])],
    });
    const harness = await RouterTestingHarness.create('/auth/register');
    const page = harness.routeDebugElement!.componentInstance as AuthPage;
    await page.submit();
    harness.detectChanges();
    expect(harness.routeNativeElement?.querySelector('[role=alert]')?.textContent)
      .toContain('Geçerli bir e-posta adresi gir.');
    expect(harness.routeNativeElement?.querySelector('input[type=password]')).toBeNull();

    await harness.navigateByUrl('/auth/confirm?token=test');
    expect(harness.routeNativeElement?.querySelector('input[type=password]')).not.toBeNull();
  });
});
