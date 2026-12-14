"use client";

import { FormEvent, Suspense, useEffect, useRef, useState } from "react";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { AuthSplitLayout } from "@/features/auth/components/AuthSplitLayout";

const MIN_PASSWORD_LENGTH = 8;

function ResetPasswordContent({
  token,
  from,
}: {
  token: string;
  from: string | null;
}) {
  const router = useRouter();

  const [newPassword, setNewPassword] = useState("");
  const [confirmPassword, setConfirmPassword] = useState("");
  const [showNewPassword, setShowNewPassword] = useState(false);
  const [showConfirmPassword, setShowConfirmPassword] = useState(false);

  const [isValidatingToken, setIsValidatingToken] = useState(true);
  const [tokenError, setTokenError] = useState<string | null>(null);
  const [formError, setFormError] = useState<string | null>(null);
  const [showRequestNewLink, setShowRequestNewLink] = useState(false);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [isSuccess, setIsSuccess] = useState(false);

  const redirectTimerRef = useRef<ReturnType<typeof setTimeout> | null>(null);
  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

  useEffect(() => {
    return () => {
      if (redirectTimerRef.current) {
        clearTimeout(redirectTimerRef.current);
        redirectTimerRef.current = null;
      }
    };
  }, []);

  useEffect(() => {
    let ignore = false;

    async function validate() {
      if (!token) {
        if (!ignore) {
          setTokenError("This password reset link is missing a token. Please request a new one.");
          setIsValidatingToken(false);
        }
        return;
      }

      try {
        const response = await fetch(`${apiUrl}/api/auth/reset-password/validate`, {
          method: "POST",
          headers: { "Content-Type": "application/json" },
          cache: "no-store",
          body: JSON.stringify({ token }),
        });
        if (!ignore) {
          if (!response.ok) {
            const data = await response.json().catch(() => null);
            setTokenError(
              data?.message ||
                "This password reset link is invalid or has expired. Please request a new one."
            );
          }
          setIsValidatingToken(false);
        }
      } catch {
        if (!ignore) {
          // Allow submission attempt if validation endpoint was unreachable due to transient error
          setIsValidatingToken(false);
        }
      }
    }

    validate();
    return () => {
      ignore = true;
    };
  }, [apiUrl, token]);

  const handleSubmit = async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    setFormError(null);
    setShowRequestNewLink(false);

    if (!token) {
      setTokenError("This password reset link is missing a token. Please request a new one.");
      return;
    }

    if (newPassword.length < MIN_PASSWORD_LENGTH) {
      setFormError(`Password must be at least ${MIN_PASSWORD_LENGTH} characters long.`);
      return;
    }

    if (newPassword !== confirmPassword) {
      setFormError("Passwords do not match.");
      return;
    }

    setIsSubmitting(true);
    try {
      const response = await fetch(`${apiUrl}/api/auth/reset-password`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        cache: "no-store",
        body: JSON.stringify({
          token,
          newPassword,
          confirmPassword,
        }),
      });

      const data = await response.json().catch(() => null);
      if (!response.ok) {
        setFormError(
          data?.message ||
            "This password reset link is invalid or has expired. Please request a new one."
        );
        setShowRequestNewLink(true);
        return;
      }

      setIsSuccess(true);
      if (from === "client" || from === "staff") {
        const target = from === "client" ? "/client/login" : "/login";
        redirectTimerRef.current = setTimeout(() => {
          router.push(target);
        }, 2500);
      }
    } catch {
      setFormError("Network error: Could not reach the server. Please try again.");
    } finally {
      setIsSubmitting(false);
    }
  };

  return (
    <AuthSplitLayout>
      <div className="mb-6 lg:hidden">
        <span className="text-lg font-bold text-[#0F292E]">OnboardFlow</span>
      </div>

      {isValidatingToken ? (
        <div className="text-sm text-slate-500">Verifying your reset link...</div>
      ) : tokenError ? (
        <div>
          <h2 className="text-2xl font-bold text-slate-900">
            Reset link unavailable
          </h2>
          <div
            role="alert"
            className="mt-4 rounded-lg border border-red-200 bg-[#FDF2F2] p-4 text-sm text-red-700"
          >
            {tokenError}
          </div>
          <div className="mt-6 space-y-2.5">
            <Link
              href="/forgot-password"
              className="w-full inline-flex items-center justify-center bg-[#0D7A78] hover:bg-[#0b6c6a] text-white py-2.5 px-4 rounded-lg font-semibold text-sm transition-colors"
            >
              Request a new reset link
            </Link>
            <Link
              href="/login"
              className="w-full inline-flex items-center justify-center bg-slate-100 hover:bg-slate-200 text-slate-700 border border-slate-200 py-2.5 px-4 rounded-lg font-medium text-sm transition-colors"
            >
              Back to sign in
            </Link>
          </div>
        </div>
      ) : isSuccess ? (
        <div>
          <h2 className="text-2xl font-bold text-slate-900">
            Password updated
          </h2>
          <div className="mt-4 rounded-lg border border-emerald-200 bg-emerald-50 p-4 text-sm text-emerald-800">
            Your password has been reset successfully. You can now sign in with your new password.
          </div>
          <div className="mt-6 space-y-2.5">
            <Link
              href="/login"
              className="w-full inline-flex items-center justify-center bg-[#0D7A78] hover:bg-[#0b6c6a] text-white py-2.5 px-4 rounded-lg font-semibold text-sm transition-colors"
            >
              Staff sign in
            </Link>
            <Link
              href="/client/login"
              className="w-full inline-flex items-center justify-center bg-slate-100 hover:bg-slate-200 text-slate-700 border border-slate-200 py-2.5 px-4 rounded-lg font-medium text-sm transition-colors"
            >
              Client portal sign in
            </Link>
          </div>
        </div>
      ) : (
        <div>
          <h2 className="text-2xl font-bold text-slate-900">
            Set a new password
          </h2>
          <p className="text-sm text-slate-500 mt-1.5">
            Choose a strong password of at least {MIN_PASSWORD_LENGTH} characters.
          </p>

          <form onSubmit={handleSubmit} noValidate className="mt-6 space-y-4">
            <div>
              <label
                htmlFor="new-password"
                className="block text-xs font-medium text-slate-600 mb-1"
              >
                New password
              </label>
              <div className="relative">
                <input
                  id="new-password"
                  type={showNewPassword ? "text" : "password"}
                  autoComplete="new-password"
                  required
                  value={newPassword}
                  placeholder="••••••••"
                  onChange={(e) => {
                    setNewPassword(e.target.value);
                    if (formError) {
                      setFormError(null);
                      setShowRequestNewLink(false);
                    }
                  }}
                  className="w-full px-3.5 py-2.5 rounded-lg border border-slate-200 bg-slate-50 text-slate-900 text-sm focus:outline-none focus:ring-2 focus:ring-[#0D7A78] focus:border-transparent transition-all pr-12"
                />
                <button
                  type="button"
                  onClick={() => setShowNewPassword((v) => !v)}
                  className="absolute inset-y-0 right-3 flex items-center text-xs text-slate-500 hover:text-slate-700"
                >
                  {showNewPassword ? "Hide" : "Show"}
                </button>
              </div>
            </div>

            <div>
              <label
                htmlFor="confirm-password"
                className="block text-xs font-medium text-slate-600 mb-1"
              >
                Confirm password
              </label>
              <div className="relative">
                <input
                  id="confirm-password"
                  type={showConfirmPassword ? "text" : "password"}
                  autoComplete="new-password"
                  required
                  value={confirmPassword}
                  placeholder="••••••••"
                  onChange={(e) => {
                    setConfirmPassword(e.target.value);
                    if (formError) {
                      setFormError(null);
                      setShowRequestNewLink(false);
                    }
                  }}
                  className="w-full px-3.5 py-2.5 rounded-lg border border-slate-200 bg-slate-50 text-slate-900 text-sm focus:outline-none focus:ring-2 focus:ring-[#0D7A78] focus:border-transparent transition-all pr-12"
                />
                <button
                  type="button"
                  onClick={() => setShowConfirmPassword((v) => !v)}
                  className="absolute inset-y-0 right-3 flex items-center text-xs text-slate-500 hover:text-slate-700"
                >
                  {showConfirmPassword ? "Hide" : "Show"}
                </button>
              </div>
            </div>

            {formError && (
              <div
                role="alert"
                className="rounded-lg border border-red-200 bg-[#FDF2F2] p-3 text-xs text-red-700 space-y-1"
              >
                <p>{formError}</p>
                {showRequestNewLink && (
                  <p>
                    <Link
                      href="/forgot-password"
                      className="font-semibold text-[#0D7A78] hover:underline"
                    >
                      Request a new reset link
                    </Link>
                  </p>
                )}
              </div>
            )}

            <div className="pt-1 space-y-2.5">
              <button
                type="submit"
                disabled={isSubmitting}
                className="w-full bg-[#0D7A78] hover:bg-[#0b6c6a] text-white py-2.5 px-4 rounded-lg font-semibold text-sm flex items-center justify-center gap-2 disabled:opacity-70 transition-colors"
              >
                {isSubmitting ? "Resetting password..." : "Reset password"}
              </button>

              <Link
                href="/login"
                className="w-full inline-flex items-center justify-center bg-slate-100 hover:bg-slate-200 text-slate-700 border border-slate-200 py-2.5 px-4 rounded-lg font-medium text-sm transition-colors"
              >
                Back to sign in
              </Link>
            </div>
          </form>
        </div>
      )}
    </AuthSplitLayout>
  );
}

function ResetPasswordWithParams() {
  const searchParams = useSearchParams();
  const token = searchParams.get("token")?.trim() ?? "";
  const from = searchParams.get("from");

  return <ResetPasswordContent key={token} token={token} from={from} />;
}

export default function ResetPasswordPage() {
  return (
    <Suspense
      fallback={
        <div className="min-h-screen bg-white flex items-center justify-center text-sm text-slate-500">
          Loading...
        </div>
      }
    >
      <ResetPasswordWithParams />
    </Suspense>
  );
}
