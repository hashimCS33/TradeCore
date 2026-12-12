/**
 * TradeCore Backend API Client (Phase 4 Contract)
 * - Same-site HttpOnly cookie authentication (`credentials: 'include'`)
 * - In-memory CSRF token (`X-CSRF-TOKEN`) — ZERO localStorage/sessionStorage token storage
 * - Idempotency-Key support for all financial mutations
 * - RFC 9457 ProblemDetails error handling
 */

export interface ProblemDetailsError {
  status: number;
  title: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

export class ApiError extends Error {
  public readonly status: number;
  public readonly problem: ProblemDetailsError;

  constructor(problem: ProblemDetailsError) {
    super(problem.detail ?? problem.title);
    this.name = 'ApiError';
    this.status = problem.status;
    this.problem = problem;
  }
}

export interface AuthUserDto {
  userId: string;
  tenantId: string;
  email: string;
  fullName: string;
  role: 'Owner' | 'WarehouseManager' | 'SalesClerk' | 'PlatformAdmin';
}

export interface LoginResponseDto {
  user: AuthUserDto;
  csrfToken: string;
}

export interface ApiRequestOptions {
  method?: 'GET' | 'POST' | 'PUT' | 'PATCH' | 'DELETE';
  body?: unknown;
  idempotencyKey?: string;
  signal?: AbortSignal;
}

export class TradeCoreApiClient {
  private readonly baseUrl: string;
  private csrfToken: string | null = null;

  constructor(baseUrl = '/api/v1') {
    this.baseUrl = baseUrl.replace(/\/+$/, '');
  }

  public setCsrfToken(token: string | null): void {
    this.csrfToken = token;
  }

  public generateIdempotencyKey(): string {
    if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
      return crypto.randomUUID();
    }
    return `idem-${Date.now()}-${Math.random().toString(36).slice(2, 11)}`;
  }

  public async ensureCsrfToken(): Promise<string> {
    if (this.csrfToken) return this.csrfToken;
    const res = await this.request<{ csrfToken: string }>('/auth/csrf', { method: 'GET' });
    this.csrfToken = res.csrfToken;
    return this.csrfToken;
  }

  public async login(email: string, password: string): Promise<LoginResponseDto> {
    const res = await this.request<LoginResponseDto>('/auth/login', {
      method: 'POST',
      body: { email, password },
    });
    this.csrfToken = res.csrfToken;
    return res;
  }

  public async logout(): Promise<void> {
    await this.request<void>('/auth/logout', { method: 'POST' });
    this.csrfToken = null;
  }

  public async getCurrentUser(): Promise<AuthUserDto> {
    return this.request<AuthUserDto>('/auth/me', { method: 'GET' });
  }

  public async request<T>(path: string, options: ApiRequestOptions = {}): Promise<T> {
    const method = options.method ?? 'GET';
    const headers: Record<string, string> = {};

    if (options.body !== undefined) {
      headers['Content-Type'] = 'application/json';
    }

    const isMutation = method !== 'GET';
    if (isMutation && path !== '/auth/login') {
      const token = await this.ensureCsrfToken();
      headers['X-CSRF-TOKEN'] = token;
    }

    if (options.idempotencyKey) {
      headers['Idempotency-Key'] = options.idempotencyKey;
    }

    const response = await fetch(`${this.baseUrl}${path}`, {
      method,
      headers,
      credentials: 'include',
      body: options.body !== undefined ? JSON.stringify(options.body) : undefined,
      signal: options.signal,
    });

    if (response.status === 204) {
      return undefined as T;
    }

    const contentType = response.headers.get('content-type') ?? '';
    const isJson = contentType.includes('json');
    const payload = isJson ? await response.json() : await response.text();

    if (!response.ok) {
      const problem: ProblemDetailsError =
        typeof payload === 'object' && payload !== null
          ? {
              status: (payload as ProblemDetailsError).status ?? response.status,
              title: (payload as ProblemDetailsError).title ?? response.statusText,
              detail: (payload as ProblemDetailsError).detail,
              errors: (payload as ProblemDetailsError).errors,
            }
          : {
              status: response.status,
              title: response.statusText,
              detail: typeof payload === 'string' ? payload : undefined,
            };
      throw new ApiError(problem);
    }

    return payload as T;
  }
}

export const apiClient = new TradeCoreApiClient();
