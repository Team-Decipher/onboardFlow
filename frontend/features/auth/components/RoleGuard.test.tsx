// @vitest-environment jsdom

import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { RoleGuard } from "./RoleGuard";
import { useAuth } from "../hooks/useAuth";

const { router } = vi.hoisted(() => ({ router: { push: vi.fn() } }));

vi.mock("next/navigation", () => ({
  useRouter: () => router,
}));

vi.mock("next/link", () => ({
  default: ({ href, children }: { href: string; children: ReactNode }) => (
    <a href={href}>{children}</a>
  ),
}));

vi.mock("../hooks/useAuth", () => ({
  useAuth: vi.fn(),
}));

const clientUser = {
  id: "client-id",
  email: "client@example.com",
  fullName: "Client User",
  role: "Client" as const,
  isActive: true,
};

const staffUser = {
  id: "staff-id",
  email: "staff@example.com",
  fullName: "Staff User",
  role: "Reviewer" as const,
  isActive: true,
};

describe("RoleGuard navigation", () => {
  beforeEach(() => {
    router.push.mockReset();
  });

  it("uses the client workspace fallback and client login route", async () => {
    const logout = vi.fn();
    vi.mocked(useAuth).mockReturnValue({
      user: clientUser,
      token: null,
      isLoading: false,
      logout,
      initials: "CU",
      isAuthenticated: true,
    });

    const { rerender } = render(
      <RoleGuard allowedRoles={["Reviewer"]}>
        <p>Restricted</p>
      </RoleGuard>
    );

    expect(screen.getByRole("link", { name: "Return to your workspace" })).toHaveAttribute(
      "href",
      "/your-onboarding"
    );
    fireEvent.click(screen.getByRole("button", { name: "Sign in with another account" }));
    expect(logout).toHaveBeenCalledOnce();

    vi.mocked(useAuth).mockReturnValue({
      user: clientUser,
      token: null,
      isLoading: false,
      logout,
      initials: "CU",
      isAuthenticated: false,
    });
    rerender(
      <RoleGuard allowedRoles={["Client"]}>
        <p>Restricted</p>
      </RoleGuard>
    );
    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/client/login"));
  });

  it("preserves staff workspace and login fallbacks", async () => {
    vi.mocked(useAuth).mockReturnValue({
      user: staffUser,
      token: "staff-token",
      isLoading: false,
      logout: vi.fn(),
      initials: "SU",
      isAuthenticated: true,
    });

    const { rerender } = render(
      <RoleGuard allowedRoles={["Administrator"]}>
        <p>Restricted</p>
      </RoleGuard>
    );
    expect(screen.getByRole("link", { name: "Return to your workspace" })).toHaveAttribute(
      "href",
      "/dashboard"
    );

    vi.mocked(useAuth).mockReturnValue({
      user: staffUser,
      token: null,
      isLoading: false,
      logout: vi.fn(),
      initials: "SU",
      isAuthenticated: false,
    });
    rerender(
      <RoleGuard allowedRoles={["Reviewer"]}>
        <p>Restricted</p>
      </RoleGuard>
    );
    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/login"));
  });
});
