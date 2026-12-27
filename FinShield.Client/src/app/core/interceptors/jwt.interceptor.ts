import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { catchError, switchMap, throwError } from 'rxjs';
import { AuthService } from '../services/auth.service';
import { environment } from '../../../environments/environment';

export const jwtInterceptor: HttpInterceptorFn = (req, next) => {
  const apiBaseUrl = environment.apiUrl.replace(/\/$/, '');
  const isApiRequest = req.url === apiBaseUrl || req.url.startsWith(`${apiBaseUrl}/`);

  if (!isApiRequest) {
    return next(req);
  }

  const auth = inject(AuthService);
  const isAuthEndpoint = /\/auth\/(login|register|refresh|logout)(\?|$)/.test(req.url);
  const token = auth.getToken();
  const authenticatedRequest = token
    ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } })
    : req;

  return next(authenticatedRequest).pipe(
    catchError((error: unknown) => {
      if (
        !(error instanceof HttpErrorResponse) ||
        error.status !== 401 ||
        isAuthEndpoint ||
        !token
      ) {
        return throwError(() => error);
      }

      return auth.refreshSession().pipe(
        switchMap(response => {
          const retry = req.clone({
            setHeaders: { Authorization: `Bearer ${response.token}` },
            withCredentials: true
          });
          return next(retry);
        }),
        catchError(refreshError => {
          auth.clearSession();
          return throwError(() => refreshError);
        })
      );
    })
  );
};
