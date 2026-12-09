// @vitest-environment jsdom

import { cleanup, render, screen } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, describe, expect, it, vi } from "vitest";
import ClientDocumentsPage from "./page";
import ClientDocumentUploadPage from "./upload/page";

vi.mock("next/navigation", () => ({
  useRouter: () => ({
    push: vi.fn(),
    replace: vi.fn(),
    refresh: vi.fn(),
  }),
  useSearchParams: () => new URLSearchParams(),
}));

vi.mock("@/features/auth/hooks/useAuth", () => ({
  useAuth: () => ({
    token: "test-client-token",
    user: {
      id: "client-1",
      fullName: "Test Client",
      email: "client@example.com",
      role: "Client",
    },
    isLoading: false,
    isAuthenticated: true,
    logout: vi.fn(),
  }),
}));

vi.mock("@/features/auth/components/RoleGuard", () => ({
  RoleGuard: ({
    children,
    loginPath,
  }: {
    children: ReactNode;
    loginPath?: string;
  }) => <div data-testid="role-guard" data-login-path={loginPath}>{children}</div>,
}));

vi.mock("@/features/auth/components/WorkspaceLayout", () => ({
  WorkspaceLayout: ({ children }: { children: ReactNode }) => <div>{children}</div>,
}));

describe("client document login fallbacks", () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it("uses client login for the documents page", async () => {
    vi.stubGlobal("fetch", vi.fn().mockResolvedValue(new Response("[]")));
    render(<ClientDocumentsPage />);

    await screen.findByText(/You have no onboarding cases/i);
    expect(screen.getByTestId("role-guard")).toHaveAttribute(
      "data-login-path",
      "/client/login"
    );
  });

  it("uses client login for the document upload page", () => {
    render(<ClientDocumentUploadPage />);

    expect(screen.getByTestId("role-guard")).toHaveAttribute(
      "data-login-path",
      "/client/login"
    );
  });
});
