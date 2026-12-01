import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { AuthService, Session } from './auth';

describe('AuthService', () => {
  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
  });
  afterEach(() => {
    TestBed.inject(HttpTestingController).verify();
    TestBed.resetTestingModule();
    sessionStorage.clear();
  });

  it('shares one refresh request and rotates the stored refresh token', async () => {
    const service = TestBed.inject(AuthService);
    const http = TestBed.inject(HttpTestingController);
    const first: Session = { accessToken: 'first', refreshToken: 'old', role: 'Customer' };
    const second: Session = { accessToken: 'second', refreshToken: 'new', role: 'Customer' };
    const login = service.login('customer@example.test', 'password');
    http.expectOne('/api/auth/login').flush(first);
    await login;
    const refresh = service.refresh('first');
    expect(service.refresh('first')).toBe(refresh);
    const request = http.expectOne('/api/auth/refresh');
    expect(request.request.body.token).toBe('old');
    request.flush(second);
    await refresh;
    expect(service.session()).toEqual(second);
  });
});
