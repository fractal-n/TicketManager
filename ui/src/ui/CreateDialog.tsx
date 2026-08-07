import { useState, type FormEvent } from "react";
import { useNavigate } from "react-router-dom";
import { api } from "../api/client";
import type { IssuePriority, IssueType } from "../api/types";
import { PRIORITIES, TYPES } from "../domain/workflow";

const PROJECT_KEY = "TM";

// Not drawn in mockups/, which shows the Create button and no dialog behind it. Added because the
// narrative journey creates an issue through the UI, and a button that cannot create one is worse
// than no button. Same reason TM-004 added /auth/me and TM-005 added /activity.
export function CreateDialog({ onClose }: { onClose: () => void }) {
  const navigate = useNavigate();
  const [title, setTitle] = useState("");
  const [type, setType] = useState<IssueType>("Task");
  const [priority, setPriority] = useState<IssuePriority>("Medium");
  const [description, setDescription] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    setError(null);

    try {
      const created = await api.createIssue({
        projectKey: PROJECT_KEY,
        type,
        title,
        priority,
        description: description === "" ? undefined : description,
      });
      onClose();
      navigate(`/issues/${created.key}`);
    } catch (failure) {
      setError(failure instanceof Error ? failure.message : String(failure));
      setBusy(false);
    }
  }

  return (
    <div className="overlay" onClick={onClose}>
      <div className="modal" onClick={(event) => event.stopPropagation()}>
        <h2>Create issue</h2>

        <form onSubmit={submit}>
          <div className="form-row">
            <label htmlFor="create-title">Title</label>
            <input
              id="create-title"
              data-testid="create-title"
              value={title}
              required
              onChange={(event) => setTitle(event.target.value)}
            />
          </div>

          <div className="form-row">
            <label htmlFor="create-type">Type</label>
            <select
              id="create-type"
              data-testid="create-type"
              value={type}
              onChange={(event) => setType(event.target.value as IssueType)}
            >
              {TYPES.map((option) => (
                <option key={option} value={option}>
                  {option}
                </option>
              ))}
            </select>
          </div>

          <div className="form-row">
            <label htmlFor="create-priority">Priority</label>
            <select
              id="create-priority"
              value={priority}
              onChange={(event) => setPriority(event.target.value as IssuePriority)}
            >
              {PRIORITIES.map((option) => (
                <option key={option} value={option}>
                  {option}
                </option>
              ))}
            </select>
          </div>

          <div className="form-row">
            <label htmlFor="create-description">Description</label>
            <input
              id="create-description"
              value={description}
              onChange={(event) => setDescription(event.target.value)}
            />
          </div>

          {error !== null && <div className="error">{error}</div>}

          <div className="modal-actions">
            <button type="button" className="btn btn-subtle" onClick={onClose}>
              Cancel
            </button>
            <button
              type="submit"
              className="btn btn-primary"
              data-testid="create-submit"
              disabled={busy}
            >
              Create
            </button>
          </div>
        </form>
      </div>
    </div>
  );
}
