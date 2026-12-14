// @vitest-environment jsdom

import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import type { ReactNode } from "react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import ForgotPasswordPage from "./page";

vi.mock("next/navigation", () => ({
  useSearchParams: () => new URLSearchParams("from=client"),
}));

vi.mock("next/link", () => ({
  default: ({ href, children }: { href: string; children: ReactNode }) => (
    <a href={href}>{children}</a>
  ),
}));

describe("ForgotPasswordPage", () => {
  beforeEach(() => {
    vi.stubGlobal("fetch", vi.fn());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it("validates email format before calling the API", async () => {
    render(<ForgotPasswordPage />);

    fireEvent.change(screen.getByLabelText("Email address"), {
      target: { value: "invalid-email" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Send reset link" }));

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "Enter a valid email address."
    );
    expect(fetch).not.toHaveBeenCalled();
  });

  it("submits email and transitions to the Check your inbox view", async () => {
    vi.mocked(fetch).mockResolvedValue(
      new Response(
        JSON.stringify({
          message: "If an account exists for that email, a reset link will arrive shortly.",
        }),
        { status: 200, headers: { "Content-Type": "application/json" } }
      )
    );

    render(<ForgotPasswordPage />);
    fireEvent.change(screen.getByLabelText("Email address"), {
      target: { value: "nimali@example.com" },
    });
    fireEvent.click(screen.getByRole("button", { name: "Send reset link" }));

    expect(await screen.findByText("Check your inbox")).toBeInTheDocument();
    expect(screen.getByText("nimali@example.com")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Back to sign in" })).toHaveAttribute(
      "href",
      "/client/login"
    );
    await waitFor(() =>
      expect(fetch).toHaveBeenCalledWith(
        "http://localhost:5000/api/auth/forgot-password",
        expect.objectContaining({
          method: "POST",
          body: JSON.stringify({ email: "nimali@example.com" }),
        })
      )
    );
  });
});
