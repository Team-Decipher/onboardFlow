// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { DocumentVersionHistory } from "./DocumentVersionHistory";
import { DocumentDownloadButton } from "./DocumentDownloadButton";
import type { DocumentVersionHistoryItem } from "../types";

const sampleVersions: DocumentVersionHistoryItem[] = [
  {
    versionId: "ver-2",
    versionNumber: 2,
    fileName: "bank-statement-corrected.pdf",
    contentType: "application/pdf",
    sizeBytes: 204800,
    uploadedAt: "2026-12-10T14:22:31.000Z",
    uploadedBy: "11111111-1111-1111-1111-111111111111",
    uploadedByName: "Ada Lovelace",
    isCurrent: true,
  },
  {
    versionId: "ver-1",
    versionNumber: 1,
    fileName: "bank-statement.pdf",
    contentType: "application/pdf",
    sizeBytes: 102400,
    uploadedAt: "2026-12-08T09:15:04.000Z",
    uploadedBy: "22222222-2222-2222-2222-222222222222",
    uploadedByName: null,
    isCurrent: false,
  },
];

describe("DocumentVersionHistory", () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("does not fetch history before expansion", () => {
    const fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);

    render(<DocumentVersionHistory caseId="case-1" documentId="doc-1" />);

    expect(screen.getByRole("button", { name: /version history/i })).toBeInTheDocument();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("lazy-loads on expand, displays uploader name with safe fallback, and exposes distinct version download labels", async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(JSON.stringify(sampleVersions), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      })
    );
    vi.stubGlobal("fetch", fetchMock);

    render(
      <DocumentVersionHistory
        caseId="case-1"
        documentId="doc-1"
        currentVersionNumber={2}
        variant="dark"
      />
    );

    fireEvent.click(screen.getByRole("button", { name: /version history/i }));

    await waitFor(() => {
      expect(screen.getByText("bank-statement-corrected.pdf")).toBeInTheDocument();
    });

    expect(fetchMock).toHaveBeenCalledTimes(1);
    const items = screen.getAllByRole("listitem");
    expect(items).toHaveLength(2);
    expect(items[0]).toHaveTextContent("v2");
    expect(items[0]).toHaveTextContent("Current");
    expect(items[0]).toHaveTextContent("By Ada Lovelace");
    expect(items[0]).not.toHaveTextContent("11111111-1111-1111-1111-111111111111");

    expect(items[1]).toHaveTextContent("v1");
    expect(items[1]).toHaveTextContent("Previous");
    expect(items[1]).toHaveTextContent("By Unknown user");
    expect(items[1]).not.toHaveTextContent("22222222-2222-2222-2222-222222222222");

    expect(
      screen.getByRole("button", {
        name: "Download bank-statement-corrected.pdf (version 2)",
      })
    ).toBeInTheDocument();
    expect(
      screen.getByRole("button", {
        name: "Download bank-statement.pdf (version 1)",
      })
    ).toBeInTheDocument();
  });

  it("resets state when documentId changes and refreshes when currentVersionNumber updates while expanded", async () => {
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce(
        new Response(JSON.stringify([sampleVersions[1]]), {
          status: 200,
          headers: { "Content-Type": "application/json" },
        })
      )
      .mockResolvedValueOnce(
        new Response(JSON.stringify(sampleVersions), {
          status: 200,
          headers: { "Content-Type": "application/json" },
        })
      )
      .mockResolvedValueOnce(
        new Response(
          JSON.stringify([
            {
              ...sampleVersions[0],
              versionId: "ver-doc-2",
              versionNumber: 1,
              fileName: "other-document.pdf",
              isCurrent: true,
            },
          ]),
          {
            status: 200,
            headers: { "Content-Type": "application/json" },
          }
        )
      );
    vi.stubGlobal("fetch", fetchMock);

    const { rerender } = render(
      <DocumentVersionHistory
        caseId="case-1"
        documentId="doc-1"
        currentVersionNumber={1}
      />
    );

    fireEvent.click(screen.getByRole("button", { name: /version history/i }));
    await waitFor(() => {
      expect(screen.getByText("bank-statement.pdf")).toBeInTheDocument();
    });
    expect(fetchMock).toHaveBeenCalledTimes(1);

    // Same document, new version uploaded while expanded -> auto-refreshes.
    rerender(
      <DocumentVersionHistory
        caseId="case-1"
        documentId="doc-1"
        currentVersionNumber={2}
      />
    );
    await waitFor(() => {
      expect(screen.getByText("bank-statement-corrected.pdf")).toBeInTheDocument();
    });
    expect(fetchMock).toHaveBeenCalledTimes(2);

    // Different document -> resets collapsed and clears stale data until re-expanded.
    rerender(
      <DocumentVersionHistory
        caseId="case-1"
        documentId="doc-2"
        currentVersionNumber={1}
      />
    );
    await waitFor(() => {
      expect(screen.queryByText("bank-statement-corrected.pdf")).not.toBeInTheDocument();
    });
    expect(screen.getByRole("button", { name: /version history/i })).toHaveAttribute(
      "aria-expanded",
      "false"
    );
    expect(fetchMock).toHaveBeenCalledTimes(2);

    fireEvent.click(screen.getByRole("button", { name: /version history/i }));
    await waitFor(() => {
      expect(screen.getByText("other-document.pdf")).toBeInTheDocument();
    });
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  it("displays a loading state while fetching", async () => {
    let resolveFetch!: (value: Response) => void;
    const pendingPromise = new Promise<Response>((resolve) => {
      resolveFetch = resolve;
    });
    vi.stubGlobal("fetch", vi.fn().mockReturnValue(pendingPromise));

    render(<DocumentVersionHistory caseId="case-1" documentId="doc-1" />);

    fireEvent.click(screen.getByRole("button", { name: /version history/i }));
    expect(screen.getByText(/loading version history/i)).toBeInTheDocument();

    resolveFetch(
      new Response(JSON.stringify(sampleVersions), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      })
    );

    await waitFor(() => {
      expect(screen.getByText("bank-statement-corrected.pdf")).toBeInTheDocument();
    });
  });

  it("distinguishes 401 session expired from 403 permission denied and retries", async () => {
    const fetchMock = vi
      .fn()
      .mockResolvedValueOnce(new Response("Unauthorized", { status: 401 }))
      .mockResolvedValueOnce(new Response("Forbidden", { status: 403 }))
      .mockResolvedValueOnce(
        new Response(JSON.stringify(sampleVersions), {
          status: 200,
          headers: { "Content-Type": "application/json" },
        })
      );
    vi.stubGlobal("fetch", fetchMock);

    render(<DocumentVersionHistory caseId="case-1" documentId="doc-1" />);

    fireEvent.click(screen.getByRole("button", { name: /version history/i }));

    await waitFor(() => {
      expect(screen.getByRole("alert")).toHaveTextContent(
        /your session has expired\. please sign in again\./i
      );
    });

    fireEvent.click(screen.getByRole("button", { name: /retry/i }));

    await waitFor(() => {
      expect(screen.getByRole("alert")).toHaveTextContent(
        /do not have permission to view this document's version history/i
      );
    });

    fireEvent.click(screen.getByRole("button", { name: /retry/i }));

    await waitFor(() => {
      expect(screen.getByText("bank-statement-corrected.pdf")).toBeInTheDocument();
    });

    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  it("gives distinct aria-labels for identical filenames with different versions", () => {
    render(
      <>
        <DocumentDownloadButton caseId="c1" documentId="d1" fileName="statement.pdf" version={2} />
        <DocumentDownloadButton caseId="c1" documentId="d1" fileName="statement.pdf" version={1} />
        <DocumentDownloadButton caseId="c1" documentId="d1" fileName="statement.pdf" />
      </>
    );

    expect(screen.getByRole("button", { name: "Download statement.pdf (version 2)" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Download statement.pdf (version 1)" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Download statement.pdf" })).toBeInTheDocument();
  });
});
