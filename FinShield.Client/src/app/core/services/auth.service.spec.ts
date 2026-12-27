import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { provideRouter } from '@angular/router';
import { AuthService } from './auth.service';

describe('AuthService', () => {
  let service: AuthService;

  beforeEach(() => {
    localStorage.clear();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideRouter([])]
    });
    service = TestBed.inject(AuthService);
  });

  afterEach(() => localStorage.clear());

  it('should be created', () => {
    expect(service).toBeTruthy();
  });

  it('loads a valid persisted user', () => {
    localStorage.setItem('fs_user', JSON.stringify({
      email: 'user@example.com',
      firstName: 'Test',
      role: 'User'
    }));

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideRouter([])]
    });
    service = TestBed.inject(AuthService);

    expect(service.currentUser()).toEqual({
      email: 'user@example.com',
      firstName: 'Test',
      role: 'User'
    });
  });

  it('clears a malformed persisted session instead of throwing', () => {
    localStorage.setItem('fs_token', 'stale-token');
    localStorage.setItem('fs_user', '{invalid-json');

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideRouter([])]
    });
    service = TestBed.inject(AuthService);

    expect(service.currentUser()).toBeNull();
    expect(localStorage.getItem('fs_user')).toBeNull();
    expect(localStorage.getItem('fs_token')).toBeNull();
  });

  it('clears a persisted user with an invalid shape', () => {
    localStorage.setItem('fs_token', 'stale-token');
    localStorage.setItem('fs_user', JSON.stringify({ email: 42 }));

    TestBed.resetTestingModule();
    TestBed.configureTestingModule({
      providers: [provideHttpClient(), provideRouter([])]
    });
    service = TestBed.inject(AuthService);

    expect(service.currentUser()).toBeNull();
    expect(localStorage.getItem('fs_user')).toBeNull();
    expect(localStorage.getItem('fs_token')).toBeNull();
  });
});
