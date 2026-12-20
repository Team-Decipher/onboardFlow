"use client";

import { useId, useRef, useState } from "react";
import { deleteDocument } from "../api";

type Props = {
  caseId: string;
  documentId: string;
  name: string;
  onDeleted: () => void;
};

export function DeleteDocumentButton({ caseId, documentId, name, onDeleted }: Props) {
  const dialog = useRef<HTMLDialogElement>(null);
  const titleId = useId();
  const [reason, setReason] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState("");

  async function submit(event: React.FormEvent) {
    event.preventDefault();
    if (busy || !reason.trim()) return;
    setBusy(true);
    setError("");
    try {
      await deleteDocument(caseId, documentId, reason);
      dialog.current?.close();
      onDeleted();
    } catch (err) {
      setError(err instanceof Error ? err.message : "Could not delete the document.");
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <button type="button" className="cursor-pointer rounded-lg border border-red-200 px-3 py-2 text-xs font-semibold text-red-700 hover:bg-red-50"
        onClick={() => {
          setReason("");
          setError("");
          dialog.current?.showModal();
        }}>
        Delete
      </button>
      <dialog ref={dialog} aria-labelledby={titleId} onCancel={(event) => { if (busy) event.preventDefault(); }}
        className="m-auto w-[calc(100%-2rem)] max-w-md rounded-2xl bg-white p-6 text-left text-sm text-slate-700 shadow-xl backdrop:bg-slate-950/50">
        <form onSubmit={submit} className="space-y-4">
          <h2 id={titleId} className="text-lg font-bold text-slate-900">Delete document?</h2>
          <p className="break-words font-semibold">{name}</p>
          <p>This removes the document from active submissions, blocks downloads of all versions, and resets the item to “Not uploaded”.</p>
          <label className="block font-semibold">
            Reason for deletion
            <textarea required maxLength={500} rows={4} disabled={busy} value={reason}
              onChange={(event) => setReason(event.target.value)}
              className="mt-2 block w-full rounded-xl border border-slate-300 p-3 font-normal focus:outline-[#0b7c74]" />
          </label>
          {reason && !reason.trim() && <p className="text-red-700">Enter a reason for deletion.</p>}
          {error && <p role="alert" className="text-red-700">{error}</p>}
          <div className="flex justify-end gap-3 text-xs font-semibold">
            <button type="button" disabled={busy} onClick={() => dialog.current?.close()}
              className="cursor-pointer rounded-xl border border-slate-200 px-4 py-2">Cancel</button>
            <button type="submit" disabled={busy || !reason.trim()}
              className="cursor-pointer rounded-xl bg-red-700 px-4 py-2 text-white hover:bg-red-800 disabled:cursor-not-allowed disabled:opacity-50">
              {busy ? "Deleting…" : "Delete document"}
            </button>
          </div>
        </form>
      </dialog>
    </>
  );
}
