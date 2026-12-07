// @vitest-environment jsdom

import { act, cleanup, render, screen, waitFor } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import Home from "./page";

const { router } = vi.hoisted(() => ({ router: { replace: vi.fn() } }));

vi.mock("next/navigation", () => ({
  useRouter: () => router,
}));

vi.mock("./login/page", () => ({
  default: () => <div data-testid="staff-login-page" />,
}));

vi.mock("./dashboard/page", () => ({
  default: () => <div data-testid="staff-dashboard-page" />,
}));

function makeToken(expiration: number) {
  const payload = btoa(JSON.stringify({ exp: expiration }))
    .replace(/=/g, "")
    .replace(/\+/g, "-")
    .replace(/\//g, "_");
  return `header.${payload}.signature`;
}

function storeUser(role: string, expiration = Date.now() / 1000 + 3600) {
  localStorage.setItem("onboardflow_token", makeToken(expiration));
  localStorage.setItem(
    "onboardflow_user",
    JSON.stringify({
      id: "user-id",
      email: "user@example.com",
      fullName: "Test User",
      role,
    })
  );
}

describe("home page role routing", () => {
  beforeEach(() => {
    cleanup();
    localStorage.clear();
    router.replace.mockReset();
  });

  afterEach(() => cleanup());

  it("redirects an authenticated Client without relying on the role cookie", async () => {
    storeUser("Client");
    render(<Home />);

    expect(screen.queryByTestId("staff-dashboard-page")).not.toBeInTheDocument();
    await waitFor(() => expect(router.replace).toHaveBeenCalledWith("/your-onboarding"));
  });

  it("sends expired Client auth state to client login", async () => {
    storeUser("Client", Date.now() / 1000 - 60);
    render(<Home />);

    expect(screen.queryByTestId("staff-dashboard-page")).not.toBeInTheDocument();
    await waitFor(() => expect(router.replace).toHaveBeenCalledWith("/client/login"));
  });

  it("preserves staff dashboard and anonymous login behavior", () => {
    storeUser("Reviewer");
    const { rerender } = render(<Home />);
    expect(screen.getByTestId("staff-dashboard-page")).toBeInTheDocument();

    act(() => {
      localStorage.clear();
      window.dispatchEvent(new Event("storage"));
    });
    rerender(<Home />);
    expect(screen.getByTestId("staff-login-page")).toBeInTheDocument();
  });
});
