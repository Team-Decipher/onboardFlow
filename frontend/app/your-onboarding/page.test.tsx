// @vitest-environment jsdom

import { cleanup, fireEvent, render, screen, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import YourOnboardingPage from "./page";
import { useAuth } from "@/features/auth/hooks/useAuth";

const { router, searchParamsRef } = vi.hoisted(() => ({
  router: { push: vi.fn() },
  searchParamsRef: { current: new URLSearchParams() },
}));

vi.mock("next/navigation", () => ({
  useRouter: () => router,
  useSearchParams: () => searchParamsRef.current,
}));

vi.mock("@/features/auth/components/WorkspaceLayout", () => ({
  WorkspaceLayout: ({ children }: { children: ReactNode }) => <div>{children}</div>,
}));

vi.mock("@/features/auth/hooks/useAuth", () => ({
  useAuth: vi.fn(),
}));

describe("YourOnboardingPage access guard", () => {
  beforeEach(() => {
    router.push.mockReset();
    searchParamsRef.current = new URLSearchParams();
    localStorage.clear();
    document.cookie = "onboardflow_token=; path=/; max-age=0";
    document.cookie = "onboardflow_role=; path=/; max-age=0";
  });

  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("redirects anonymous users to the client login page", async () => {
    vi.mocked(useAuth).mockReturnValue({
      user: null,
      token: null,
      isLoading: false,
      logout: vi.fn(),
      initials: "??",
      isAuthenticated: false,
    });

    render(<YourOnboardingPage />);

    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/client/login"));
    expect(screen.queryByRole("heading", { name: "Your Onboarding" })).not.toBeInTheDocument();
  });

  it("allows Client users and denies staff users", () => {
    vi.mocked(useAuth).mockReturnValue({
      user: {
        id: "client-id",
        email: "client@example.com",
        fullName: "Client User",
        role: "Client",
        isActive: true,
      },
      token: "client-token",
      isLoading: false,
      logout: vi.fn(),
      initials: "CU",
      isAuthenticated: true,
    });

    const { rerender } = render(<YourOnboardingPage />);
    expect(screen.getByRole("heading", { name: "Your Onboarding" })).toBeInTheDocument();

    vi.mocked(useAuth).mockReturnValue({
      user: {
        id: "staff-id",
        email: "admin@example.com",
        fullName: "Admin User",
        role: "Administrator",
        isActive: true,
      },
      token: "staff-token",
      isLoading: false,
      logout: vi.fn(),
      initials: "AU",
      isAuthenticated: true,
    });

    rerender(<YourOnboardingPage />);
    expect(screen.getByRole("heading", { name: /don't have access/i })).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Your Onboarding" })).not.toBeInTheDocument();
  });

  it("clears a prior 403 state and loads the client's own case when returning to /your-onboarding", async () => {
    vi.mocked(useAuth).mockReturnValue({
      user: {
        id: "client-id",
        email: "client@example.com",
        fullName: "Jordan Lee",
        role: "Client",
        isActive: true,
      },
      token: "client-token",
      isLoading: false,
      logout: vi.fn(),
      initials: "JL",
      isAuthenticated: true,
    });

    searchParamsRef.current = new URLSearchParams("caseId=other-client-case");

    const fetchMock = vi.fn().mockImplementation((url: string) => {
      if (url.includes("/api/cases/other-client-case")) {
        return Promise.resolve(new Response(JSON.stringify({ message: "Forbidden" }), { status: 403 }));
      }
      return Promise.resolve(
        new Response(
          JSON.stringify({
            id: "own-case-id",
            clientOrganisationId: "org-a",
            caseReference: "CASE-2026-0142",
            clientCode: "CL-1042",
            clientOrganisationName: "Aurelia Manufacturing Ltd",
            clientTypeName: "Enterprise",
            checklistTemplateName: "Enterprise onboarding v3",
            caseOwnerName: "Maya Chen",
            caseOwnerEmail: "maya@onboardflow.com",
            startDate: "2026-10-12T00:00:00Z",
            stage: "Document review",
            status: "In progress",
            progressPercentage: 50,
            requiredApprovedCount: 1,
            requiredTotalCount: 2,
            checklistItems: [],
            timelineEvents: [],
          }),
          { status: 200 }
        )
      );
    });
    vi.stubGlobal("fetch", fetchMock);

    const { rerender } = render(<YourOnboardingPage />);

    await waitFor(() =>
      expect(screen.getByRole("heading", { name: "Access restricted" })).toBeInTheDocument()
    );
    expect(screen.queryByText(/CASE-2026-0142/)).not.toBeInTheDocument();

    const returnLink = screen.getByRole("link", { name: "Return to my onboarding case" });
    expect(returnLink).toHaveAttribute("href", "/your-onboarding");

    // Simulate Next.js URL update back to /your-onboarding (caseId removed)
    searchParamsRef.current = new URLSearchParams();
    fireEvent.click(returnLink);
    rerender(<YourOnboardingPage />);

    await waitFor(() =>
      expect(screen.getByText(/Aurelia Manufacturing Ltd · Your case CASE-2026-0142/)).toBeInTheDocument()
    );
    expect(screen.queryByRole("heading", { name: "Access restricted" })).not.toBeInTheDocument();
  });
});
