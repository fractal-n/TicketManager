// The wire contract, mirrored from src/TicketManager.Application. Enums are string unions because
// the API serialises them with JsonStringEnumConverter - the member name, exactly as declared.

export type IssueType = "Epic" | "Story" | "Task" | "Bug";
export type IssueStatus = "Backlog" | "Todo" | "InProgress" | "InReview" | "Done";
export type IssuePriority = "Low" | "Medium" | "High" | "Critical";
export type IssueSort = "Newest" | "Oldest" | "Priority";

export interface UserResponse {
  id: string;
  email: string;
  displayName: string;
}

export interface AuthResponse {
  accessToken: string;
  expiresAt: string;
  user: UserResponse;
}

export interface PagedResponse<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface IssueSummary {
  id: string;
  key: string;
  type: IssueType;
  title: string;
  status: IssueStatus;
  priority: IssuePriority;
  storyPoints: number | null;
  assigneeId: string | null;
}

export interface IssueResponse {
  id: string;
  key: string;
  type: IssueType;
  title: string;
  description: string | null;
  status: IssueStatus;
  priority: IssuePriority;
  storyPoints: number | null;
  assigneeId: string | null;
  reporterId: string;
  parentId: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface BoardColumn {
  status: IssueStatus;
  items: IssueSummary[];
}

export interface BoardResponse {
  projectKey: string;
  columns: BoardColumn[];
}

export interface ActivityResponse {
  id: string;
  actorId: string;
  field: string;
  oldValue: string | null;
  newValue: string | null;
  occurredAt: string;
}

export interface IssueSearchQuery {
  q?: string;
  type?: IssueType;
  status?: IssueStatus;
  /** A user id, or the literal "unassigned". */
  assigneeId?: string;
  /** Matches the epic's whole two-level subtree, not just its direct children. */
  epicId?: string;
  priority?: IssuePriority;
  sort?: IssueSort;
  page?: number;
  pageSize?: number;
}
