// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { DeleteDocumentButton } from "./DeleteDocumentButton";

const request = vi.fn<typeof fetch>();

beforeEach(() => {
  vi.stubGlobal("fetch", request);
  // jsdom does not implement the native dialog methods in all versions.
  Object.defineProperties(HTMLDialogElement.prototype, {
    showModal: { configurable: true, value() { this.open = true; } },
    close: { configurable: true, value() { this.open = false; } },
  });
});

afterEach(() => {
  cleanup();
  request.mockReset();
  vi.unstubAllGlobals();
});

function openDialog() {
  const onDeleted = vi.fn();
  render(<DeleteDocumentButton caseId="case" documentId="doc" name="proof.pdf" onDeleted={onDeleted} />);
  fireEvent.click(screen.getByRole("button", { name: "Delete" }));
  return {
    onDeleted,
    reason: screen.getByLabelText("Reason for deletion"),
    confirm: screen.getByRole("button", { name: "Delete document" }),
    cancel: screen.getByRole("button", { name: "Cancel" }),
  };
}

describe("DeleteDocumentButton", () => {
  it("requires a nonblank reason and clears the form on cancellation", () => {
    const { reason, confirm, cancel, onDeleted } = openDialog();
    expect(screen.getByRole("dialog")).toHaveTextContent("proof.pdf");
    expect(confirm).toBeDisabled();
    fireEvent.change(reason, { target: { value: "   " } });
    expect(confirm).toBeDisabled();
    expect(screen.getByText("Enter a reason for deletion.")).toBeVisible();
    fireEvent.change(reason, { target: { value: "Wrong file" } });
    fireEvent.click(cancel);
    expect(screen.queryByRole("dialog")).toBeNull();
    fireEvent.click(screen.getByRole("button", { name: "Delete" }));
    expect(reason).toHaveValue("");
    expect(request).not.toHaveBeenCalled();
    expect(onDeleted).not.toHaveBeenCalled();
  });

  it("disables controls while deleting and reports success once", async () => {
    const { reason, confirm, cancel, onDeleted } = openDialog();
    let finish!: (response: Response) => void;
    request.mockReturnValueOnce(new Promise<Response>((resolve) => { finish = resolve; }));
    fireEvent.change(reason, { target: { value: "  Wrong file  " } });
    fireEvent.click(confirm);
    expect(request).toHaveBeenCalledWith(expect.stringContaining("/api/cases/case/documents/doc"),
      expect.objectContaining({ method: "DELETE", body: JSON.stringify({ reason: "Wrong file" }) }));
    expect(confirm).toBeDisabled();
    expect(cancel).toBeDisabled();
    expect(reason).toBeDisabled();
    expect(onDeleted).not.toHaveBeenCalled();
    finish(new Response("{}"));
    await waitFor(() => expect(onDeleted).toHaveBeenCalledTimes(1));
    expect(screen.queryByRole("dialog")).toBeNull();
  });

  it.each([
    [401, "Your session has expired. Please sign in again."],
    [403, "You do not have permission to delete documents."],
    [409, "The submission changed."],
  ] as const)("keeps the reason and displays the %i error", async (status, message) => {
    const { reason, confirm, onDeleted } = openDialog();
    request.mockResolvedValueOnce(Response.json({ detail: "The submission changed." }, { status }));
    fireEvent.change(reason, { target: { value: "Wrong file" } });
    fireEvent.click(confirm);
    expect(await screen.findByRole("alert")).toHaveTextContent(message);
    expect(reason).toHaveValue("Wrong file");
    expect(confirm).toBeEnabled();
    expect(onDeleted).not.toHaveBeenCalled();
  });
});
