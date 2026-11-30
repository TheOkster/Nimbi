import { useEffect, useState } from "react";
import { api } from "../api/client";
import type { LibraryGame } from "../types";

export default function GameNotesPanel({ game, saving, saveChanges }: {
  game: LibraryGame;
  saving: boolean;
  saveChanges: (write: () => Promise<void>, onSaved: () => void) => Promise<void>;
}) {
  const [personalEditing, setPersonalEditing] = useState(false);
  const [personalNotes, setPersonalNotes] = useState(game.notes);
  const [personalRating, setPersonalRating] = useState(game.rating);
  const [ratingChanged, setRatingChanged] = useState(false);

  useEffect(() => {
    if (!personalEditing) {
      setPersonalNotes(game.notes);
      setPersonalRating(game.rating);
    }
  }, [game, personalEditing]);

  function savePersonalDetails() {
    void saveChanges(() => api.editPersonal(game.id, {
      notes: personalNotes, rating: personalRating, ratingPercent: ratingChanged ? personalRating * 20 : game.personalRatingPercent,
    }), () => { setRatingChanged(false); setPersonalEditing(false); });
  }

  return (
    <section className={`glass-panel notes-panel ${personalEditing ? "editing" : ""}`}>
      <header>
        <div>
          <p className="panel-kicker">Your library</p>
          <h2>Notes & Rating</h2>
        </div>
        {!personalEditing && <button onClick={() => setPersonalEditing(true)}>Edit</button>}
      </header>
      {personalEditing ? (
        <div className="personal-editor">
          <label>
            Personal notes
            <textarea
              autoFocus
              value={personalNotes}
              onChange={(event) => setPersonalNotes(event.target.value)}
              placeholder="Current objectives, build ideas, or anything worth remembering…"
            />
          </label>
          <fieldset>
            <legend>My rating</legend>
            <div className="inline-rating">
              {[1, 2, 3, 4, 5].map((star) => (
                <button
                  type="button"
                  key={star}
                  aria-label={`Rate ${star} out of 5`}
                  className={star <= personalRating ? "selected" : ""}
                  onClick={() => { setRatingChanged(true); setPersonalRating(personalRating === star ? 0 : star); }}
                >
                  ★
                </button>
              ))}
            </div>
          </fieldset>
          <div className="personal-editor-actions">
            <button onClick={() => {
              setPersonalNotes(game.notes);
              setPersonalRating(game.rating);
              setPersonalEditing(false);
            }}>Cancel</button>
            <button className="primary" disabled={saving} onClick={savePersonalDetails}>Save</button>
          </div>
        </div>
      ) : (
        <>
          <p className={game.notes ? "" : "muted-copy"}>
            {game.notes || "Add notes, objectives, or anything you want to remember."}
          </p>
          <small>My rating</small>
          <div className={`stars ${game.rating ? "" : "unrated"}`}>
            {game.personalRatingPercent != null ? `${game.personalRatingPercent} / 100` : [1, 2, 3, 4, 5].map((star) => star <= game.rating ? "★" : "☆").join("")}
            {!game.rating && game.personalRatingPercent == null && <span>Not rated</span>}
          </div>
        </>
      )}
    </section>
  );
}
