import { useRef, useState, type FormEvent } from "react";
import { NavLink, Outlet, useNavigate } from "react-router-dom";
import { useAuth } from "../auth/AuthContext";
import { Avatar, initials } from "./Badges";
import { CreateDialog } from "./CreateDialog";

export function AppShell() {
  const { user, users, devMode, signOut, switchUser } = useAuth();
  const navigate = useNavigate();
  const menu = useRef<HTMLDetailsElement>(null);
  const [creating, setCreating] = useState(false);
  const [search, setSearch] = useState("");
  const [switchError, setSwitchError] = useState<string | null>(null);

  // <details> keeps the mockup's markup and its keyboard behaviour for free. The only thing it does
  // not do is close when an item inside it is chosen, which is what this is for.
  function closeMenu() {
    if (menu.current !== null) {
      menu.current.open = false;
    }
  }

  function runSearch(event: FormEvent) {
    event.preventDefault();
    navigate(search === "" ? "/backlog" : `/backlog?q=${encodeURIComponent(search)}`);
  }

  return (
    <div className="app">
      <header className="topbar">
        <div className="brand">
          <span className="brand-mark">TM</span> TicketManager
        </div>

        <form className="topbar-search" onSubmit={runSearch}>
          <input
            type="search"
            placeholder="Search issues..."
            aria-label="Search issues"
            data-testid="topbar-search"
            value={search}
            onChange={(event) => setSearch(event.target.value)}
          />
        </form>

        <div className="topbar-spacer" />

        <button
          className="btn btn-primary"
          data-testid="create-open"
          onClick={() => setCreating(true)}
        >
          Create
        </button>

        <details className="user-menu" ref={menu}>
          {/* Initials as text, not an <Avatar>: summary already carries .avatar, and nesting one
              inside it would draw a circle inside a circle. */}
          <summary className="avatar" data-testid="current-user" title={user?.displayName ?? ""}>
            {user === null ? "--" : initials(user.displayName)}
          </summary>

          <div className="menu">
            <div className="menu-user">
              <Avatar name={user?.displayName ?? null} large />
              <div>
                <strong>{user?.displayName}</strong>
                <span>{user?.email}</span>
              </div>
            </div>

            <div className="menu-sep" />

            {devMode && (
              <>
                <div className="menu-heading">Switch user - dev only</div>
                {users
                  .filter((candidate) => candidate.id !== user?.id)
                  .map((candidate) => (
                    <a
                      key={candidate.id}
                      className="menu-item"
                      href="#"
                      data-testid={`switch-user-${candidate.email}`}
                      onClick={(event) => {
                        event.preventDefault();
                        closeMenu();
                        setSwitchError(null);
                        // Caught rather than left to reject unhandled: a rejection here would surface
                        // only as a console line, and the menu would silently keep the old identity.
                        void switchUser(candidate.email).catch(() =>
                          setSwitchError(`Could not switch to ${candidate.displayName}.`),
                        );
                      }}
                    >
                      <Avatar name={candidate.displayName} /> {candidate.displayName}
                    </a>
                  ))}
                {switchError !== null && <div className="error">{switchError}</div>}
                <p className="menu-note">
                  <code>GET /auth/dev-token?email=</code> - Development only; the route does not
                  exist elsewhere.
                </p>
                <div className="menu-sep" />
              </>
            )}

            <a
              className="menu-item"
              href="#"
              data-testid="sign-out"
              onClick={(event) => {
                event.preventDefault();
                closeMenu();
                signOut();
              }}
            >
              Sign out
            </a>
          </div>
        </details>
      </header>

      <nav className="sidebar">
        <div className="sidebar-project">
          <span className="brand-mark">TM</span>
          <div>
            <strong>TicketManager</strong>
            <span>Kanban project</span>
          </div>
        </div>

        {/* NavLink sets aria-current="page" on the anchor itself when active, which is exactly what
            the mockups' .nav-item[aria-current="page"] rule selects on. No active class needed. */}
        <div className="sidebar-heading">Planning</div>
        <NavLink className="nav-item" to="/backlog">
          Backlog
        </NavLink>
        <NavLink className="nav-item" to="/board">
          Board
        </NavLink>
      </nav>

      <main className="main">
        <Outlet />
      </main>

      {creating && <CreateDialog onClose={() => setCreating(false)} />}
    </div>
  );
}
