import { Navigate, Route, Routes } from "react-router-dom";
import { useAuth } from "./auth/AuthContext";
import { Backlog } from "./screens/Backlog";
import { Board } from "./screens/Board";
import { IssueDetail } from "./screens/IssueDetail";
import { Login } from "./screens/Login";
import { AppShell } from "./ui/AppShell";
import type { ReactNode } from "react";

export function App() {
  return (
    <Routes>
      <Route path="/login" element={<Login />} />
      <Route
        element={
          <RequireAuth>
            <AppShell />
          </RequireAuth>
        }
      >
        <Route path="/board" element={<Board />} />
        <Route path="/backlog" element={<Backlog />} />
        <Route path="/issues/:key" element={<IssueDetail />} />
      </Route>
      <Route path="*" element={<Navigate to="/board" replace />} />
    </Routes>
  );
}

// Renders nothing until the stored token has been checked. Without that gate a refresh on any deep
// route bounces through /login for one frame before landing back where it started.
function RequireAuth({ children }: { children: ReactNode }) {
  const { user, ready } = useAuth();

  if (!ready) return null;
  if (user === null) return <Navigate to="/login" replace />;

  return <>{children}</>;
}
