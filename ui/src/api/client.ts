import type {
  ActivityResponse,
  AuthResponse,
  BoardResponse,
  IssuePriority,
  IssueResponse,
  IssueSearchQuery,
  IssueStatus,
  IssueSummary,
  IssueType,
  PagedResponse,
  UserResponse,
} from "./types";

const TOKEN_KEY = "tm.token";

export function readToken(): string | null {
  return localStorage.getItem(TOKEN_KEY);
}

export function writeToken(token: string | null): void {
  if (token === null) {
    localStorage.removeItem(TOKEN_KEY);
  } else {
    localStorage.setItem(TOKEN_KEY, token);
  }
}

// Carries the status so a caller can branch on it - the board tells a 409 (illegal transition, show
// the reason and revert) apart from anything else purely by this field.
export class ApiError extends Error {
  constructor(
    readonly status: number,
    message: string,
  ) {
    super(message);
    this.name = "ApiError";
  }
}

// Every error from this API is ProblemDetails, and `detail` is the exception message - for a 409 it
// already reads "Cannot transition from Backlog to Done.", which is better than anything the client
// could compose. Falling back through title to statusText covers a body that is not JSON at all.
async function describe(response: Response): Promise<string> {
  try {
    const problem: unknown = await response.json();
    if (problem !== null && typeof problem === "object") {
      const { detail, title } = problem as { detail?: string; title?: string };
      if (detail) return detail;
      if (title) return title;
    }
  } catch {
    // Falls through to the status text below.
  }

  return response.statusText || `Request failed with ${response.status}.`;
}

async function request<T>(
  method: string,
  path: string,
  body?: unknown,
  authenticated = true,
): Promise<T> {
  const headers: Record<string, string> = {};

  if (body !== undefined) {
    headers["Content-Type"] = "application/json";
  }

  const token = authenticated ? readToken() : null;
  if (token !== null) {
    headers.Authorization = `Bearer ${token}`;
  }

  const response = await fetch(`/api/v1${path}`, {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
  });

  if (!response.ok) {
    throw new ApiError(response.status, await describe(response));
  }

  return (await response.json()) as T;
}

export const api = {
  login: (email: string, password: string) =>
    request<AuthResponse>("POST", "/auth/login", { email, password }, false),

  devToken: (email?: string) =>
    request<AuthResponse>(
      "GET",
      email ? `/auth/dev-token?email=${encodeURIComponent(email)}` : "/auth/dev-token",
      undefined,
      false,
    ),

  me: () => request<UserResponse>("GET", "/auth/me"),

  users: () => request<PagedResponse<UserResponse>>("GET", "/users"),

  board: (projectKey: string) => request<BoardResponse>("GET", `/boards/${projectKey}`),

  issue: (key: string) => request<IssueResponse>("GET", `/issues/${key}`),

  activity: (key: string) =>
    request<PagedResponse<ActivityResponse>>("GET", `/issues/${key}/activity`),

  createIssue: (issue: {
    projectKey: string;
    type: IssueType;
    title: string;
    description?: string;
    priority?: IssuePriority;
  }) => request<IssueResponse>("POST", "/issues", issue),

  transition: (key: string, toStatus: IssueStatus) =>
    request<IssueResponse>("POST", `/issues/${key}/transition`, { toStatus }),

  assign: (key: string, assigneeId: string | null) =>
    request<IssueResponse>("POST", `/issues/${key}/assign`, { assigneeId }),

  searchIssues: (query: IssueSearchQuery) =>
    request<PagedResponse<IssueSummary>>("GET", `/issues${queryString(query)}`),
};

// Omits anything unset rather than sending it empty. No typed parameter on this API binds an empty
// value, so `?status=` is a 400 where an absent `status` is "no filter" - the distinction is not
// cosmetic. -> docs/architecture.md, Contracts.
function queryString(query: IssueSearchQuery): string {
  const parameters = new URLSearchParams();

  for (const [name, value] of Object.entries(query)) {
    if (value !== undefined && value !== "") {
      parameters.set(name, String(value));
    }
  }

  const rendered = parameters.toString();
  return rendered === "" ? "" : `?${rendered}`;
}
