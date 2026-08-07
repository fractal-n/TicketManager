import { Link } from "react-router-dom";
import type { IssueSummary, UserResponse } from "../api/types";
import { Avatar, PriorityText, StatusBadge, TypeBadge, Points } from "./Badges";

interface Props {
  items: IssueSummary[];
  users: UserResponse[];
  /** The detail screen's child list has no header row; the backlog does. */
  showHeader?: boolean;
}

export function IssueTable({ items, users, showHeader = true }: Props) {
  function assigneeName(assigneeId: string | null): string | null {
    if (assigneeId === null) return null;
    return users.find((candidate) => candidate.id === assigneeId)?.displayName ?? null;
  }

  return (
    <table className="list">
      {showHeader && (
        <thead>
          <tr>
            <th style={{ width: 96 }}>Type</th>
            <th style={{ width: 76 }}>Key</th>
            <th>Summary</th>
            <th style={{ width: 118 }}>Status</th>
            <th style={{ width: 96 }}>Priority</th>
            <th style={{ width: 52 }}>Pts</th>
            <th style={{ width: 130 }}>Assignee</th>
          </tr>
        </thead>
      )}
      <tbody>
        {items.map((issue) => (
          <tr key={issue.key} className={issue.type === "Epic" ? "epic-row" : undefined}>
            <td>
              <TypeBadge type={issue.type} />
            </td>
            <td>
              <Link to={`/issues/${issue.key}`}>
                <span className="key">{issue.key}</span>
              </Link>
            </td>
            <td className="cell-title">{issue.title}</td>
            <td>
              <StatusBadge status={issue.status} />
            </td>
            <td>
              <PriorityText priority={issue.priority} />
            </td>
            <td>
              <Points points={issue.storyPoints} />
            </td>
            <td>
              <Avatar name={assigneeName(issue.assigneeId)} />
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
