"use client";

import { FormEvent, useRef, useState } from "react";
import Link from "next/link";
import { useRouter } from "next/navigation";
import type { UserProfile } from "@/features/auth/types/auth.types";

interface ClientLoginResponse {
  token: string;
  user: UserProfile;
}

function isClientLoginResponse(value: unknown): value is ClientLoginResponse {
  if (typeof value !== "object" || value === null || !("token" in value) || !("user" in value)) {
    return false;
  }

  const user = value.user;
  return (
    typeof value.token === "string" &&
    value.token.length > 0 &&
    typeof user === "object" &&
    user !== null &&
    "id" in user &&
    typeof user.id === "string" &&
    "email" in user &&
    typeof user.email === "string" &&
    "fullName" in user &&
    typeof user.fullName === "string" &&
    "role" in user &&
    user.role === "Client" &&
    "clientOrganisationId" in user &&
    typeof user.clientOrganisationId === "string" &&
    user.clientOrganisationId.length > 0
  );
}

export default function ClientLoginPage() {
  const router = useRouter();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [isLoading, setIsLoading] = useState(false);
  const [loginError, setLoginError] = useState(false);
  const isSubmittingRef = useRef(false);
  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (isSubmittingRef.current) return;

    isSubmittingRef.current = true;
    setIsLoading(true);
    setLoginError(false);

    try {
      const response = await fetch(`${apiUrl}/api/auth/login`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ email, password, role: "Client" }),
      });

      if (!response.ok) {
        setLoginError(true);
        return;
      }

      const data: unknown = await response.json();
      if (!isClientLoginResponse(data)) {
        setLoginError(true);
        return;
      }

      localStorage.setItem("onboardflow_token", data.token);
      localStorage.setItem("onboardflow_user", JSON.stringify(data.user));
      document.cookie = `onboardflow_token=${data.token}; path=/; max-age=28800; SameSite=Lax`;
      document.cookie = `onboardflow_role=${data.user.role}; path=/; max-age=28800; SameSite=Lax`;
      router.push("/your-onboarding");
    } catch {
      setLoginError(true);
    } finally {
      isSubmittingRef.current = false;
      setIsLoading(false);
    }
  };

  return (
    <main className="min-h-screen bg-slate-50 px-4 py-10 sm:px-6 lg:flex lg:items-center lg:justify-center">
      <div className="mx-auto w-full max-w-md">
        <div className="rounded-2xl border border-slate-200 bg-white p-6 shadow-sm sm:p-8">
          <div className="mb-8">
            <Link href="/" className="text-lg font-bold text-[#0F292E]">
              OnboardFlow
            </Link>
            <p className="mt-1 text-xs font-semibold uppercase tracking-widest text-teal-700">
              Client Portal
            </p>
            <h1 className="mt-6 text-2xl font-bold text-slate-900">
              Sign in to your account
            </h1>
            <p className="mt-2 text-sm text-slate-600">
              Access your onboarding progress and requested documents.
            </p>
          </div>

          <form onSubmit={handleSubmit} className="space-y-5">
            <div>
              <label
                htmlFor="client-email"
                className="mb-1 block text-sm font-medium text-slate-700"
              >
                Email address
              </label>
              <input
                id="client-email"
                type="email"
                autoComplete="email"
                required
                value={email}
                onChange={(event) => {
                  setEmail(event.target.value);
                  setLoginError(false);
                }}
                className="w-full rounded-lg border border-slate-300 bg-white px-3.5 py-3 text-sm text-slate-900 outline-none transition focus:border-teal-700 focus:ring-2 focus:ring-teal-700/20"
              />
            </div>

            <div>
              <div className="mb-1 flex items-center justify-between">
                <label
                  htmlFor="client-password"
                  className="text-sm font-medium text-slate-700"
                >
                  Password
                </label>
                <Link
                  href="/forgot-password?from=client"
                  className="text-xs text-teal-700 hover:underline"
                >
                  Forgot password?
                </Link>
              </div>
              <input
                id="client-password"
                type="password"
                autoComplete="current-password"
                required
                value={password}
                onChange={(event) => {
                  setPassword(event.target.value);
                  setLoginError(false);
                }}
                className="w-full rounded-lg border border-slate-300 bg-white px-3.5 py-3 text-sm text-slate-900 outline-none transition focus:border-teal-700 focus:ring-2 focus:ring-teal-700/20"
              />
            </div>

            {loginError && (
              <div
                role="alert"
                className="rounded-lg border border-red-200 bg-red-50 p-3 text-sm text-red-700"
              >
                <p className="font-semibold">Unable to sign in</p>
                <p className="mt-0.5 text-xs">
                  Check your email and password, then try again.
                </p>
              </div>
            )}

            <button
              type="submit"
              disabled={isLoading}
              className="w-full rounded-lg bg-[#0D7A78] px-4 py-3 text-sm font-semibold text-white transition-colors hover:bg-[#0b6c6a] disabled:cursor-not-allowed disabled:opacity-70"
            >
              {isLoading ? "Signing in..." : "Sign in"}
            </button>
          </form>

          <p className="mt-6 text-center text-sm text-slate-600">
            Are you a staff member?{" "}
            <Link href="/login" className="font-semibold text-teal-700 hover:underline">
              Staff sign in
            </Link>
          </p>
        </div>
      </div>
    </main>
  );
}
