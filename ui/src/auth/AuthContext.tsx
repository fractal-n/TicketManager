import { createContext, use, useCallback, useEffect, useState, type ReactNode } from "react";
import { api, readToken, writeToken } from "../api/client";
import type { UserResponse } from "../api/types";

interface AuthValue {
  user: UserResponse | null;
  users: UserResponse[];
  /** False until the stored token has been checked, so a refresh does not flash the login screen. */
  ready: boolean;
  /** True when GET /auth/dev-token answered, which is the only honest test for Development. */
  devMode: boolean;
  signIn: (email: string, password: string) => Promise<void>;
  signOut: () => void;
  switchUser: (email: string) => Promise<void>;
}

const AuthContext = createContext<AuthValue | null>(null);

export function useAuth(): AuthValue {
  const value = use(AuthContext);
  if (value === null) {
    throw new Error("useAuth was called outside AuthProvider.");
  }
  return value;
}

export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<UserResponse | null>(null);
  const [users, setUsers] = useState<UserResponse[]>([]);
  const [ready, setReady] = useState(false);
  const [devMode, setDevMode] = useState(false);

  // Asking the API, not the bundle. import.meta.env.DEV is false in the build the API serves even
  // when the API itself runs Development - the bundle's build mode and the server's environment are
  // different things, and conflating them hides the switcher exactly where it is wanted. The route
  // is anonymous and mints a throwaway token, which is discarded.
  useEffect(() => {
    let cancelled = false;

    api
      .devToken()
      .then(() => !cancelled && setDevMode(true))
      .catch(() => !cancelled && setDevMode(false));

    return () => {
      cancelled = true;
    };
  }, []);

  // A stored token can be for a user who no longer exists, or be signed with a key the API has since
  // replaced. /auth/me is the cheapest thing that tells the two apart from "no token at all".
  useEffect(() => {
    let cancelled = false;

    if (readToken() === null) {
      setReady(true);
      return;
    }

    api
      .me()
      .then((me) => !cancelled && setUser(me))
      .catch(() => {
        writeToken(null);
      })
      .finally(() => !cancelled && setReady(true));

    return () => {
      cancelled = true;
    };
  }, []);

  // Every avatar and both assignee controls need a name for an id, and the set is static - there is
  // no registration endpoint. One fetch, held here rather than repeated per screen.
  useEffect(() => {
    if (user === null) return;

    let cancelled = false;
    api
      .users()
      .then((page) => !cancelled && setUsers(page.items))
      .catch(() => !cancelled && setUsers([]));

    return () => {
      cancelled = true;
    };
  }, [user]);

  const signIn = useCallback(async (email: string, password: string) => {
    const auth = await api.login(email, password);
    writeToken(auth.accessToken);
    setUser(auth.user);
  }, []);

  const switchUser = useCallback(async (email: string) => {
    const auth = await api.devToken(email);
    writeToken(auth.accessToken);
    setUser(auth.user);
  }, []);

  const signOut = useCallback(() => {
    writeToken(null);
    setUser(null);
  }, []);

  return (
    <AuthContext value={{ user, users, ready, devMode, signIn, signOut, switchUser }}>
      {children}
    </AuthContext>
  );
}
