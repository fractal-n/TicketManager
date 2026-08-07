import type { IssuePriority, IssueStatus, IssueType } from "../api/types";

// Mirrors Domain/Issues/IssueWorkflow.cs, which stays authoritative. It is duplicated here because
// the API publishes no allowed-transitions field and the issue detail screen must offer only the
// legal moves - mockups/README.md calls that out as intended behaviour.
//
// The board deliberately does NOT read this. It posts every drop and surfaces the 409, so the one
// screen where a drift between these two tables could hide is the one screen that cannot drift.
export const ALLOWED_TRANSITIONS: Record<IssueStatus, IssueStatus[]> = {
  Backlog: ["Todo"],
  Todo: ["Backlog", "InProgress"],
  InProgress: ["Todo", "InReview"],
  InReview: ["InProgress", "Done"],
  Done: ["Todo"],
};

// Declaration order from the C# enum, which is also the order the board returns its columns in.
export const STATUSES: IssueStatus[] = ["Backlog", "Todo", "InProgress", "InReview", "Done"];
export const TYPES: IssueType[] = ["Epic", "Story", "Task", "Bug"];
export const PRIORITIES: IssuePriority[] = ["Critical", "High", "Medium", "Low"];

const STATUS_LABELS: Record<IssueStatus, string> = {
  Backlog: "Backlog",
  Todo: "To Do",
  InProgress: "In Progress",
  InReview: "In Review",
  Done: "Done",
};

const STATUS_CLASSES: Record<IssueStatus, string> = {
  Backlog: "status-backlog",
  Todo: "status-todo",
  InProgress: "status-progress",
  InReview: "status-review",
  Done: "status-done",
};

export function statusLabel(status: IssueStatus): string {
  return STATUS_LABELS[status];
}

export function statusClass(status: IssueStatus): string {
  return STATUS_CLASSES[status];
}
