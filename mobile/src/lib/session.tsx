import { createContext, use, useCallback, useEffect, useMemo, useState, type ReactNode } from 'react';

import { api, ApiError, cleanAddress, setServer, type User } from './api';
import { stopPushes } from './push';
import { storage } from './storage';

const KEY = 'session';
const SERVER_KEY = 'server';

type Session = {
  /** undefined while the saved login is being read, null when logged out. */
  user: User | null | undefined;
  /** Last used server address, for builds without a fixed one. */
  server: string;
  signIn: (username: string, password: string, server: string) => Promise<void>;
  signOut: () => Promise<void>;
  /** Runs a call as the current user; logs out if the server no longer accepts the login. */
  authorized: <T>(run: (token: string) => Promise<T>) => Promise<T>;
};

const SessionContext = createContext<Session | null>(null);

export function SessionProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<User | null | undefined>(undefined);
  const [server, setServerState] = useState('');

  useEffect(() => {
    Promise.all([storage.get(KEY), storage.get(SERVER_KEY)])
      .then(([savedUser, savedServer]) => {
        setServer(savedServer ?? '');
        setServerState(savedServer ?? '');
        setUser(savedUser ? JSON.parse(savedUser) : null);
      })
      .catch(() => setUser(null));
  }, []);

  const signIn = useCallback(async (username: string, password: string, address: string) => {
    setServer(address);
    const signedIn = await api.login(username, password);
    await storage.set(SERVER_KEY, cleanAddress(address));
    setServerState(cleanAddress(address));
    await storage.set(KEY, JSON.stringify(signedIn));
    setUser(signedIn);
  }, []);

  const token = user?.token;

  const signOut = useCallback(async () => {
    if (token) {
      try {
        await api.logout(token);
      } catch {
        // The server still thinks this phone is logged in, so refuse its pushes here.
        await stopPushes();
      }
    }
    await storage.remove(KEY);
    setUser(null);
  }, [token]);

  const authorized = useCallback(
    async <T,>(run: (token: string) => Promise<T>) => {
      if (!token) throw new ApiError('You are logged out.', 401);
      try {
        return await run(token);
      } catch (e) {
        if (e instanceof ApiError && e.status === 401) {
          await storage.remove(KEY);
          // A newer login may have replaced this one while the call was running.
          setUser((current) => (current?.token === token ? null : current));
        }
        throw e;
      }
    },
    [token]
  );

  const value = useMemo(() => ({ user, server, signIn, signOut, authorized }), [user, server, signIn, signOut, authorized]);
  return <SessionContext value={value}>{children}</SessionContext>;
}

export function useSession(): Session {
  const session = use(SessionContext);
  if (!session) throw new Error('useSession needs a SessionProvider');
  return session;
}
