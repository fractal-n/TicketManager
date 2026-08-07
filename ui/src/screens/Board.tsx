import { useCallback, useEffect, useRef, useState } from "react";
import {
  DndContext,
  KeyboardSensor,
  PointerSensor,
  useDraggable,
  useDroppable,
  useSensor,
  useSensors,
  type DragEndEvent,
} from "@dnd-kit/core";
import { useNavigate } from "react-router-dom";
import { ApiError, api } from "../api/client";
import type { BoardColumn, IssueStatus, IssueSummary, IssueType, UserResponse } from "../api/types";
import { useAuth } from "../auth/AuthContext";
import { statusLabel, TYPES } from "../domain/workflow";
import { Avatar, PriorityText, Points, TypeBadge } from "../ui/Badges";

const PROJECT_KEY = "TM";

export function Board() {
  const { users } = useAuth();
  const [columns, setColumns] = useState<BoardColumn[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [assignee, setAssignee] = useState("");
  const [type, setType] = useState("");
  const inFlight = useRef(false);

  const load = useCallback(async () => {
    try {
      const board = await api.board(PROJECT_KEY);
      setColumns(board.columns);
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : String(failure));
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  // A drag start needs 5px of movement before it counts, so a plain click still opens the card.
  // KeyboardSensor is what makes the board reachable without a pointer at all.
  const sensors = useSensors(
    useSensor(PointerSensor, { activationConstraint: { distance: 5 } }),
    useSensor(KeyboardSensor),
  );

  // Moves the card locally first, then posts. The server is the only authority on whether the move is
  // legal - this does not consult the transition table, so an illegal drop produces a real 409 whose
  // detail names both states, and the optimistic move is rolled back.
  async function onDragEnd(event: DragEndEvent) {
    const target = event.over?.id;
    if (columns === null || target === undefined) return;

    const key = String(event.active.id);
    const toStatus = target as IssueStatus;
    const from = columns.find((column) => column.items.some((issue) => issue.key === key));

    if (from === undefined || from.status === toStatus) return;

    // One at a time. Two overlapping drags each capture their own snapshot, so a rollback from the
    // first can restore a board the second has already moved past - and can reinstate a move the
    // server rejected. Refusing the second drop is far cheaper than reconciling two snapshots.
    if (inFlight.current) return;
    inFlight.current = true;

    const before = columns;
    setColumns(move(columns, key, toStatus));
    setError(null);

    try {
      await api.transition(key, toStatus);
    } catch (failure) {
      setColumns(before);
      setError(
        failure instanceof ApiError
          ? failure.message
          : `Could not move ${key} to ${statusLabel(toStatus)}.`,
      );
      return;
    } finally {
      inFlight.current = false;
    }

    // Outside the rollback path. By here the server has accepted the move, so a refresh that fails is
    // a stale board rather than a failed transition, and rolling back would contradict Postgres while
    // blaming the drag. load() reports its own failure.
    await load();
  }

  if (columns === null) {
    return <p className="muted">{error ?? "Loading the board..."}</p>;
  }

  return (
    <>
      <div className="page-header">
        <div>
          <h1>Board</h1>
          <p>
            Columns order by creation date. Dragging a card between columns changes its status -
            there is no reordering within a column.
          </p>
        </div>
      </div>

      {/* No epic filter, unlike mockups/board.html: IssueSummary carries no parentId, so the board
          response alone cannot tell which epic a card belongs to. The backlog has ?epicId= for that. */}
      <div className="toolbar">
        <select
          aria-label="Filter by assignee"
          value={assignee}
          onChange={(event) => setAssignee(event.target.value)}
        >
          <option value="">All assignees</option>
          {users.map((candidate) => (
            <option key={candidate.id} value={candidate.id}>
              {candidate.displayName}
            </option>
          ))}
          <option value="unassigned">Unassigned</option>
        </select>

        <select
          aria-label="Filter by type"
          value={type}
          onChange={(event) => setType(event.target.value)}
        >
          <option value="">All types</option>
          {TYPES.map((option) => (
            <option key={option} value={option}>
              {option}
            </option>
          ))}
        </select>

        <button
          className="btn btn-subtle"
          onClick={() => {
            setAssignee("");
            setType("");
          }}
        >
          Clear filters
        </button>
      </div>

      {error !== null && <div className="error">{error}</div>}

      <DndContext sensors={sensors} onDragEnd={(event) => void onDragEnd(event)}>
        <section className="board">
          {columns.map((column) => (
            <Column
              key={column.status}
              status={column.status}
              items={column.items.filter((issue) => matches(issue, assignee, type))}
              users={users}
            />
          ))}
        </section>
      </DndContext>
    </>
  );
}

function matches(issue: IssueSummary, assignee: string, type: string): boolean {
  if (type !== "" && issue.type !== (type as IssueType)) return false;
  if (assignee === "") return true;
  if (assignee === "unassigned") return issue.assigneeId === null;
  return issue.assigneeId === assignee;
}

// Rebuilt rather than mutated, so React sees new arrays and the optimistic render actually happens.
function move(columns: BoardColumn[], key: string, toStatus: IssueStatus): BoardColumn[] {
  const moving = columns.flatMap((column) => column.items).find((issue) => issue.key === key);
  if (moving === undefined) return columns;

  return columns.map((column) => {
    if (column.status === toStatus) {
      return { ...column, items: [...column.items, { ...moving, status: toStatus }] };
    }
    return { ...column, items: column.items.filter((issue) => issue.key !== key) };
  });
}

function Column({
  status,
  items,
  users,
}: {
  status: IssueStatus;
  items: IssueSummary[];
  users: UserResponse[];
}) {
  const { isOver, setNodeRef } = useDroppable({ id: status });

  return (
    <div
      ref={setNodeRef}
      className={isOver ? "column is-over" : "column"}
      data-testid={`board-column-${status}`}
    >
      <div className="column-header">
        <span className="column-title">{statusLabel(status)}</span>
        <span className="column-count">{items.length}</span>
      </div>

      {items.length === 0 && <div className="column-empty">Nothing here</div>}

      {items.map((issue) => (
        <Card key={issue.key} issue={issue} users={users} />
      ))}
    </div>
  );
}

function Card({ issue, users }: { issue: IssueSummary; users: UserResponse[] }) {
  const navigate = useNavigate();
  const { attributes, listeners, setNodeRef, transform, isDragging } = useDraggable({
    id: issue.key,
  });

  const assigneeName =
    issue.assigneeId === null
      ? null
      : (users.find((candidate) => candidate.id === issue.assigneeId)?.displayName ?? null);

  return (
    <div
      ref={setNodeRef}
      className={isDragging ? "card is-dragging" : "card"}
      data-testid={`issue-card-${issue.key}`}
      data-issue-key={issue.key}
      data-status={issue.status}
      style={
        transform === null
          ? undefined
          : { transform: `translate3d(${transform.x}px, ${transform.y}px, 0)` }
      }
      onClick={() => navigate(`/issues/${issue.key}`)}
      {...listeners}
      {...attributes}
    >
      <p className="card-title">{issue.title}</p>
      <div className="card-meta">
        <TypeBadge type={issue.type} />
        <span className="key">{issue.key}</span>
        <span className="spacer" />
        {issue.storyPoints === null ? (
          <PriorityText priority={issue.priority} />
        ) : (
          <Points points={issue.storyPoints} />
        )}
        <Avatar name={assigneeName} />
      </div>
    </div>
  );
}
