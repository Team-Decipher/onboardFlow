// @vitest-environment jsdom

import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { beforeEach, describe, expect, it, vi } from "vitest";
import LoginPage from "./page";

const { router } = vi.hoisted(() => ({ router: { push: vi.fn() } }));

vi.mock("next/navigation", () => ({
  useRouter: () => router,
}));

vi.mock("next/link", () => ({
  default: ({
    href,
    children,
  }: {
    href: string;
    children: ReactNode;
  }) => <a href={href}>{children}</a>,
}));

describe("existing staff login", () => {
  beforeEach(() => {
    localStorage.clear();
    router.push.mockReset();
    vi.stubGlobal(
      "fetch",
      vi.fn().mockResolvedValue(
        new Response(
          JSON.stringify({
            token: "staff.jwt.token",
            user: {
              id: "manager-id",
              email: "manager@example.com",
              fullName: "Manager User",
              role: "OnboardingManager",
            },
          }),
          { status: 200, headers: { "Content-Type": "application/json" } }
        )
      )
    );
  });

  it("continues sending the selected staff role and redirects as before", async () => {
    render(<LoginPage />);
    expect(screen.queryByRole("button", { name: "Client" })).not.toBeInTheDocument();
    expect(
      screen.getByRole("link", { name: "Sign in to the client portal" })
    ).toHaveAttribute("href", "/client/login");
    fireEvent.click(screen.getByRole("button", { name: "Onboarding Manager" }));
    fireEvent.change(screen.getByLabelText("Email address"), {
      target: { value: "manager@example.com" },
    });
    fireEvent.change(screen.getByLabelText("Password"), {
      target: { value: "correct-password" },
    });
    fireEvent.click(screen.getByRole("button", { name: /sign in/i }));

    await waitFor(() => expect(router.push).toHaveBeenCalledWith("/overview"));
    expect(JSON.parse(vi.mocked(fetch).mock.calls[0][1]?.body as string)).toMatchObject({
      role: "OnboardingManager",
    });
  });
});
