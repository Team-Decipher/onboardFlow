// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import { afterEach, describe, expect, it, vi } from "vitest";
import { DocumentVersionHistory } from "./DocumentVersionHistory";
import type { DocumentVersionHistoryItem } from "../types";

const downloadButtonCalls: Array<{
  caseId: string;
  documentId: string;
  fileName: string;
  version?: number;
}> = [];

vi.mock("./DocumentDownloadButton", () => ({
  DocumentDownloadButton: (props: {
    caseId: string;
    documentId: string;
    fileName: string;
    version?: number;
  }) => {
    downloadButtonCalls.push(props);
    return (
      <button type="button" data-testid={`download-v${props.version}`}>
        Download v{props.version}
      </button>
    );
  },
}));

const sampleVersions: DocumentVersionHistoryItem[] = [
  {
    versionId: "ver-2",
    versionNumber: 2,
    fileName: "bank-statement-corrected.pdf",
    contentType: "application/pdf",
    sizeBytes: 204800,
    uploadedAt: "2026-12-10T14:22:31.000Z",
    uploadedBy: "user-client-1",
    isCurrent: true,
  },
  {
    versionId: "ver-1",
    versionNumber: 1,
    fileName: "bank-statement.pdf",
    contentType: "application/pdf",
    sizeBytes: 102400,
    uploadedAt: "2026-12-08T09:15:04.000Z",
    uploadedBy: "user-client-1",
    isCurrent: false,
  },
];

describe("DocumentVersionHistory", () => {
  afterEach(() => {
    cleanup();
    downloadButtonCalls.length = 0;
    vi.unstubAllGlobals();
  });

  it("does not fetch history before expansion", () => {
    const fetchMock = vi.fn();
    vi.stubGlobal("fetch", fetchMock);

    render(<DocumentVersionHistory caseId="case-1" documentId="doc-1" />);

    expect(screen.getByRole("button", { name: /version history/i })).toBeInTheDocument();
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it("lazy-loads on expand, displays newest first, marks Current/Previous, and passes version to download button", async () => {
    const fetchMock = vi.fn().mockResolvedValue(
      new Response(JSON.stringify(sampleVersions), {
        status: 200,
        headers: { "Content-Type": "application/json" },
      })
    );
    vi.stubGlobal("fetch", fetchMock);

    render(<DocumentVersionHistory caseId="case-1" documentId="doc-1" variant="dark" />);

    fireEvent.click(screen.getByRole("button", { name: /version history/i }));

    await waitFor(() => {
      expect(screen.getByText("bank-statement-corrected.pdf")).toBeInTheDocument();
    });

    expect(fetchMock).toHaveBeenCalledTimes(1);
    const items = screen.getAllByRole("listitem");
    expect(items).toHaveLength(2);
    expect(items[0]).toHaveTextContent("v2");
    expect(items[0]).toHaveTextContent("Current");
    expect(items[1]).toHaveTextContent("v1");
    expect(items[1]).toHaveTextContent("Previous");

    expect(downloadButtonCalls).toEqual([
      {
        caseId: "case-1",
        documentId: "doc-1",
        fileName: "bank-statement-corrected.pdf",
        version: 2,
      },
      {
        caseId: "case-1",
        documentId: "doc-1",
        fileName: "bank-statement.pdf",
        version: 1,
      },
    ]);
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

  it("shows error state and retries when requested", async () => {
    const fetchMock = vi
      .fn()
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
        /do not have permission to view this document's version history/i
      );
    });

    fireEvent.click(screen.getByRole("button", { name: /retry/i }));

    await waitFor(() => {
      expect(screen.getByText("bank-statement-corrected.pdf")).toBeInTheDocument();
    });

    expect(fetchMock).toHaveBeenCalledTimes(2);
  });
});
