import type { IssuePriority, IssueStatus, IssueType } from "../api/types";
import { statusClass, statusLabel } from "../domain/workflow";

export function TypeBadge({ type }: { type: IssueType }) {
  return <span className={`type type-${type.toLowerCase()}`}>{type}</span>;
}

export function StatusBadge({ status }: { status: IssueStatus }) {
  return <span className={`status ${statusClass(status)}`}>{statusLabel(status)}</span>;
}

export function PriorityText({ priority }: { priority: IssuePriority }) {
  return <span className={`prio prio-${priority.toLowerCase()}`}>{priority}</span>;
}

export function Points({ points }: { points: number | null }) {
  if (points === null) return null;
  return (
    <span className="points" title="Story points">
      {points}
    </span>
  );
}

export function Avatar({ name, large = false }: { name: string | null; large?: boolean }) {
  if (name === null) {
    return (
      <span className="avatar avatar-empty" title="Unassigned">
        &mdash;
      </span>
    );
  }

  return (
    <span className={large ? "avatar avatar-lg" : "avatar"} title={name}>
      {initials(name)}
    </span>
  );
}

// Two letters, matching the mockups. A single-word display name still yields two rather than one,
// because a one-letter circle reads as a rendering bug.
export function initials(name: string): string {
  const words = name.trim().split(/\s+/);

  if (words.length > 1) {
    return (words[0][0] + words[words.length - 1][0]).toUpperCase();
  }

  return name.slice(0, 2).toUpperCase();
}
