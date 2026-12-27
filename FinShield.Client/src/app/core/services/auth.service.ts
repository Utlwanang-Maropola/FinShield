import { Injectable, signal } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { Router } from '@angular/router';
import { finalize, Observable, shareReplay, tap } from 'rxjs';
import { AuthResponse } from '../models/models';
import { environment } from '../../../environments/environment';

type CurrentUser = { email: string; firstName: string; role: string };

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly TOKEN_KEY = 'fs_token';
  private readonly USER_KEY = 'fs_user';

  currentUser = signal<CurrentUser | null>(this.loadUser());
  private refreshInFlight: Observable<AuthResponse> | null = null;

  constructor(private http: HttpClient, private router: Router) {}

  login(email: string, password: string) {
    return this.http
      .post<AuthResponse>(`${environment.apiUrl}/auth/login`, { email, password }, { withCredentials: true })
      .pipe(tap(res => this.setSession(res)));
  }

  register(email: string, password: string, firstName: string, lastName: string) {
    return this.http
      .post<AuthResponse>(`${environment.apiUrl}/auth/register`, { email, password, firstName, lastName }, { withCredentials: true })
      .pipe(tap(res => this.setSession(res)));
  }

  refreshSession(): Observable<AuthResponse> {
    if (!this.refreshInFlight) {
      this.refreshInFlight = this.http
        .post<AuthResponse>(`${environment.apiUrl}/auth/refresh`, {}, { withCredentials: true })
        .pipe(
          tap(res => this.setSession(res)),
          finalize(() => this.refreshInFlight = null),
          shareReplay({ bufferSize: 1, refCount: false })
        );
    }

    return this.refreshInFlight;
  }

  logout() {
    this.http.post(`${environment.apiUrl}/auth/logout`, {}, { withCredentials: true })
      .subscribe({ complete: () => this.clearSession(), error: () => this.clearSession() });
  }

  clearSession() {
    localStorage.removeItem(this.TOKEN_KEY);
    localStorage.removeItem(this.USER_KEY);
    this.currentUser.set(null);
    this.router.navigate(['/auth/login']);
  }

  getToken = () => localStorage.getItem(this.TOKEN_KEY);
  isAuthenticated = () => !!this.getToken();
  isAdmin = () => this.currentUser()?.role === 'Admin';

  private setSession(res: AuthResponse) {
    localStorage.setItem(this.TOKEN_KEY, res.token);
    const user: CurrentUser = {
      email: res.email,
      firstName: res.firstName,
      role: res.role
    };
    localStorage.setItem(this.USER_KEY, JSON.stringify(user));
    this.currentUser.set(user);
  }

  private loadUser(): CurrentUser | null {
    try {
      const stored = localStorage.getItem(this.USER_KEY);
      if (!stored) return null;

      const user: unknown = JSON.parse(stored);
      if (
        typeof user !== 'object' ||
        user === null ||
        !('email' in user) ||
        !('firstName' in user) ||
        !('role' in user) ||
        typeof user.email !== 'string' ||
        typeof user.firstName !== 'string' ||
        typeof user.role !== 'string'
      ) {
        throw new Error('Stored user session has an invalid shape.');
      }

      return { email: user.email, firstName: user.firstName, role: user.role };
    } catch {
      localStorage.removeItem(this.USER_KEY);
      localStorage.removeItem(this.TOKEN_KEY);
      return null;
    }
  }
}
