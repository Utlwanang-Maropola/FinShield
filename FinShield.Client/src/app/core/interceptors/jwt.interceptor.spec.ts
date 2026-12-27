import { TestBed } from '@angular/core/testing';
import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { AuthService } from '../services/auth.service';
import { jwtInterceptor } from './jwt.interceptor';

describe('jwtInterceptor', () => {
  let http: HttpClient;
  let httpTesting: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([jwtInterceptor])),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: { getToken: () => 'test-jwt-token' } }
      ]
    });

    http = TestBed.inject(HttpClient);
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpTesting.verify());

  it('adds the bearer token to FinShield API requests', () => {
    http.get('/api/transactions').subscribe();

    const request = httpTesting.expectOne('/api/transactions');
    expect(request.request.headers.get('Authorization')).toBe('Bearer test-jwt-token');
    request.flush([]);
  });

  it('does not send the bearer token to external URLs', () => {
    http.get('https://example.com/resource').subscribe();

    const request = httpTesting.expectOne('https://example.com/resource');
    expect(request.request.headers.has('Authorization')).toBeFalse();
    request.flush({});
  });

  it('does not send the bearer token to paths outside the API base path', () => {
    http.get('/apiary/resource').subscribe();

    const request = httpTesting.expectOne('/apiary/resource');
    expect(request.request.headers.has('Authorization')).toBeFalse();
    request.flush({});
  });
});
