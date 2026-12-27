import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { AuthService } from '../services/auth.service';
import { environment } from '../../../environments/environment';

// Attach credentials only to requests targeting the configured API base path.
// This prevents the bearer token from being sent to unrelated third-party URLs.
export const jwtInterceptor: HttpInterceptorFn = (req, next) => {
  const apiBaseUrl = environment.apiUrl.replace(/\/$/, '');
  const isApiRequest =
    req.url === apiBaseUrl ||
    req.url.startsWith(`${apiBaseUrl}/`);

  if (!isApiRequest) {
    return next(req);
  }

  const token = inject(AuthService).getToken();

  if (token) {
    req = req.clone({
      setHeaders: { Authorization: `Bearer ${token}` }
    });
  }

  return next(req);
};
