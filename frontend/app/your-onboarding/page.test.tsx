// @vitest-environment jsdom

import { cleanup, render, screen, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import YourOnboardingPage from "./page";
import { useAuth } from "@/features/auth/hooks/useAuth";

const { router } = vi.hoisted(() => ({ router: { push: vi.fn() } }));

vi.mock("next/navigation", () => ({
  useRouter: () => router,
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
    localStorage.clear();
    document.cookie = "onboardflow_token=; path=/; max-age=0";
    document.cookie = "onboardflow_role=; path=/; max-age=0";
  });

  afterEach(() => cleanup());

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
});
