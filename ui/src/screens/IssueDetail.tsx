import { useCallback, useEffect, useState, type ReactNode } from "react";
import { Link, useParams } from "react-router-dom";
import { ApiError, api } from "../api/client";
import type { ActivityResponse, IssueResponse, IssueSummary, UserResponse } from "../api/types";
import { useAuth } from "../auth/AuthContext";
import { ALLOWED_TRANSITIONS, statusLabel } from "../domain/workflow";
import { Avatar, Points, PriorityText, StatusBadge, TypeBadge } from "../ui/Badges";
import { IssueTable } from "../ui/IssueTable";

export function IssueDetail() {
  const { key = "" } = useParams();
  const { users } = useAuth();
  const [issue, setIssue] = useState<IssueResponse | null>(null);
  const [activity, setActivity] = useState<ActivityResponse[]>([]);
  const [children, setChildren] = useState<IssueSummary[]>([]);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    setError(null);

    try {
      const [detail, history] = await Promise.all([api.issue(key), api.activity(key)]);
      setIssue(detail);
      setActivity(history.items);

      // Skipped for Task and Bug, which cannot have children. epicId is not epic-only: it matches the
      // direct children and grandchildren of whatever id it is given, so a Story's tasks come back too.
      if (detail.type === "Epic" || detail.type === "Story") {
        const subtree = await api.searchIssues({ epicId: detail.id, pageSize: 100 });
        setChildren(subtree.items);
      } else {
        setChildren([]);
      }
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : String(failure));
    }
  }, [key]);

  useEffect(() => {
    void load();
  }, [load]);

  async function run(action: Promise<unknown>) {
    setError(null);

    try {
      await action;
    } catch (failure) {
      setError(
        failure instanceof ApiError ? failure.message : "The request failed. See the console.",
      );
      return;
    }

    // Reload outside the catch: once the server has accepted the change, a failed re-read is a stale
    // screen rather than a rejected request, and reporting it as the latter would be a lie. load()
    // sets its own error.
    await load();
  }

  if (issue === null) {
    return <p className="muted">{error ?? "Loading..."}</p>;
  }

  const allowed = ALLOWED_TRANSITIONS[issue.status];

  return (
    <div className="detail">
      <div>
        <div className="breadcrumb">
          <TypeBadge type={issue.type} />
          <span className="key">{issue.key}</span>
        </div>

        <h1 data-testid="issue-title">{issue.title}</h1>

        {/* Only the legal moves are offered, which is why the workflow table is mirrored in the
            client at all. The board takes the opposite approach on purpose. */}
        <div className="toolbar">
          {allowed.map((target, index) => (
            <button
              key={target}
              className={index === 0 ? "btn btn-primary" : "btn"}
              data-testid={`transition-${target}`}
              onClick={() => void run(api.transition(issue.key, target))}
            >
              Move to {statusLabel(target)}
            </button>
          ))}
          <span className="key" title="Only transitions the workflow table allows are offered">
            {allowed.length} of 5 statuses reachable from {statusLabel(issue.status)}
          </span>
        </div>

        {error !== null && <div className="error">{error}</div>}

        {issue.description !== null && issue.description !== "" && (
          <div className="section">
            <h2>Description</h2>
            <div className="prose">
              <p>{issue.description}</p>
            </div>
          </div>
        )}

        {children.length > 0 && (
          <div className="section">
            <h2>Child issues</h2>
            <div className="panel">
              <IssueTable items={children} users={users} showHeader={false} />
            </div>
          </div>
        )}

        <div className="section">
          <h2>Comments</h2>
          <div className="pending">
            <span className="pending-tag">Not implemented - live demo slice</span>
            <p style={{ margin: 0 }}>
              Specified in <code>docs/architecture.md</code>, unbuilt on purpose. <code>GET</code> /{" "}
              <code>POST /api/v1/issues/{"{key}"}/comments</code>, <code>PATCH</code> /{" "}
              <code>DELETE /api/v1/comments/{"{id}"}</code>.
            </p>
          </div>
        </div>

        <div className="section">
          <h2>Activity</h2>
          <ul className="activity" data-testid="activity">
            {activity.map((entry) => (
              <li key={entry.id}>
                <Avatar name={nameFor(users, entry.actorId)} />
                <div className="activity-body">
                  <div>
                    <strong>{nameFor(users, entry.actorId) ?? "Someone"}</strong>{" "}
                    {entry.field === "Created" ? (
                      "created this issue"
                    ) : (
                      <>
                        changed <em>{entry.field}</em> from <em>{entry.oldValue ?? "nothing"}</em>{" "}
                        to <em>{entry.newValue ?? "nothing"}</em>
                      </>
                    )}
                  </div>
                  <span className="activity-time">{when(entry.occurredAt)}</span>
                </div>
              </li>
            ))}
          </ul>
        </div>
      </div>

      <aside>
        <div className="fields">
          <Field label="Status">
            <span data-testid="issue-status">
              <StatusBadge status={issue.status} />
            </span>
          </Field>
          <Field label="Type">
            <TypeBadge type={issue.type} />
          </Field>
          <Field label="Assignee">
            <select
              aria-label="Assignee"
              data-testid="assignee"
              value={issue.assigneeId ?? ""}
              onChange={(event) =>
                void run(
                  api.assign(issue.key, event.target.value === "" ? null : event.target.value),
                )
              }
            >
              <option value="">Unassigned</option>
              {users.map((candidate) => (
                <option key={candidate.id} value={candidate.id}>
                  {candidate.displayName}
                </option>
              ))}
            </select>
          </Field>
          <Field label="Reporter">
            <Avatar name={nameFor(users, issue.reporterId)} />{" "}
            {nameFor(users, issue.reporterId) ?? "Unknown"}
          </Field>
          <Field label="Priority">
            <PriorityText priority={issue.priority} />
          </Field>
          <Field label="Points">
            <Points points={issue.storyPoints} />
          </Field>
          <Field label="Created">{when(issue.createdAt)}</Field>
          <Field label="Updated">{when(issue.updatedAt)}</Field>
        </div>

        <div className="section" style={{ marginTop: 20 }}>
          <h2>Labels</h2>
          <div className="pending">
            <span className="pending-tag">Not implemented - live demo slice</span>
            <p style={{ margin: "0 0 8px" }}>
              <code>GET /api/v1/labels</code>, <code>&amp;label=</code> on issue search, and the{" "}
              <code>IssueLabel</code> join table. Schema is designed; the endpoints are not built.
            </p>
          </div>
        </div>

        <p className="muted" style={{ marginTop: 16 }}>
          <Link to="/board">Back to the board</Link>
        </p>
      </aside>
    </div>
  );
}

function Field({ label, children }: { label: string; children: ReactNode }) {
  return (
    <div className="field">
      <span className="field-label">{label}</span>
      <span className="field-value">{children}</span>
    </div>
  );
}

function nameFor(users: UserResponse[], id: string | null): string | null {
  if (id === null) return null;
  return users.find((candidate) => candidate.id === id)?.displayName ?? null;
}

function when(timestamp: string): string {
  return new Date(timestamp).toLocaleString();
}
