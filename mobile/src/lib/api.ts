export type User = { token: string; username: string; displayName: string };
export type Message = { id: number; title: string; body: string; sentUtc: string; read: boolean };

export class ApiError extends Error {
  constructor(
    message: string,
    /** HTTP status, or 0 if the server could not be reached. */
    readonly status: number
  ) {
    super(message);
  }
}

/** Fixed when the app is built. Test builds may leave it out; the login screen then asks for it. */
export const hasFixedServer = !!process.env.EXPO_PUBLIC_API_URL;
let baseUrl = cleanAddress(process.env.EXPO_PUBLIC_API_URL ?? '');

export function cleanAddress(address: string): string {
  const trimmed = address.trim().replace(/\/+$/, '');
  return trimmed === '' || /^https?:\/\//i.test(trimmed) ? trimmed : `http://${trimmed}`;
}

export function setServer(address: string) {
  if (!hasFixedServer) baseUrl = cleanAddress(address);
}

const TIMEOUT_MS = 15000;

async function call<T>(method: string, path: string, token?: string, body?: unknown): Promise<T> {
  if (!baseUrl) throw new ApiError('Enter the server address.', 0);

  const abort = new AbortController();
  const timer = setTimeout(() => abort.abort(), TIMEOUT_MS);
  try {
    const response = await fetch(baseUrl + path, {
      method,
      signal: abort.signal,
      headers: {
        ...(body === undefined ? {} : { 'Content-Type': 'application/json' }),
        ...(token ? { Authorization: `Bearer ${token}` } : {}),
      },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    const text = await response.text();
    if (!response.ok) throw new ApiError(errorText(text), response.status);
    return (text ? JSON.parse(text) : undefined) as T;
  } catch (e) {
    if (e instanceof ApiError) throw e;
    throw new ApiError('Cannot reach the server. Check your connection and try again.', 0);
  } finally {
    clearTimeout(timer);
  }
}

function errorText(text: string): string {
  try {
    const { error } = JSON.parse(text);
    if (typeof error === 'string') return error;
  } catch {
    // Not from our server, for example a proxy's error page.
  }
  return 'Something went wrong. Please try again.';
}

export const api = {
  login: (username: string, password: string) => call<User>('POST', '/api/login', undefined, { username, password }),
  logout: (token: string) => call<void>('POST', '/api/logout', token),
  registerDevice: (token: string, pushToken: string) => call<void>('PUT', '/api/device', token, { pushToken }),
  messages: (token: string, before?: number) =>
    call<Message[]>('GET', '/api/messages' + (before === undefined ? '' : `?before=${before}`), token),
  message: (token: string, id: number) => call<Message>('GET', `/api/messages/${id}`, token),
  markRead: (token: string, id: number) => call<void>('POST', `/api/messages/${id}/read`, token),
};
