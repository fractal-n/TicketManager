import { useState, type FormEvent } from "react";
import { Navigate } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";

export function Login() {
  const { user, ready, devMode, signIn, switchUser } = useAuth();
  const [email, setEmail] = useState("alice@ticketmanager.local");
  const [password, setPassword] = useState("Password123!");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  if (!ready) return null;
  if (user !== null) return <Navigate to="/board" replace />;

  // Login answers 401 for a wrong password, an unknown email AND a missing field, deliberately - the
  // response never reveals whether an account exists. So there is one message to show, not three.
  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);

    try {
      await signIn(email, password);
    } catch {
      setError("Sign in failed. Check the email and password.");
      setBusy(false);
    }
  }

  return (
    <main className="auth">
      <div className="auth-card">
        <div className="brand">
          <span className="brand-mark">TM</span> TicketManager
        </div>
        <p className="auth-sub">Sign in to continue</p>

        <form onSubmit={submit}>
          <div className="form-row">
            <label htmlFor="email">Email</label>
            <input
              id="email"
              type="email"
              autoComplete="username"
              data-testid="login-email"
              value={email}
              onChange={(event) => setEmail(event.target.value)}
            />
          </div>

          <div className="form-row">
            <label htmlFor="password">Password</label>
            <input
              id="password"
              type="password"
              autoComplete="current-password"
              data-testid="login-password"
              value={password}
              onChange={(event) => setPassword(event.target.value)}
            />
          </div>

          {error !== null && <div className="error">{error}</div>}

          <button
            className="btn btn-primary"
            type="submit"
            data-testid="login-submit"
            disabled={busy}
            style={{ width: "100%", justifyContent: "center" }}
          >
            Sign in
          </button>
        </form>

        <div className="auth-hint">
          You will rarely see this screen: a Development token lasts 30 days, so the only two ways
          here are a first visit with nothing in storage and Sign out. Sign out exists for switching
          users, not for security - assignment and "assigned to me" are invisible from one account.
          {devMode && (
            <>
              <br />
              <br />
              <a
                href="#"
                data-testid="dev-token"
                onClick={(event) => {
                  event.preventDefault();
                  void switchUser("alice@ticketmanager.local").catch(() =>
                    setError("Dev token request failed."),
                  );
                }}
              >
                Use a dev token instead &rarr;
              </a>
            </>
          )}
        </div>
      </div>
    </main>
  );
}
