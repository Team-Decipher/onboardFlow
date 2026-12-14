"use client";

import { FormEvent, Suspense, useEffect, useState } from "react";
import Link from "next/link";
import { useSearchParams } from "next/navigation";
import { AuthSplitLayout } from "@/features/auth/components/AuthSplitLayout";

function isValidEmail(value: string): boolean {
  return /^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(value.trim());
}

function ForgotPasswordContent() {
  const searchParams = useSearchParams();
  const from = searchParams.get("from");
  const backToSignInHref = from === "client" ? "/client/login" : "/login";

  const [email, setEmail] = useState("");
  const [submittedEmail, setSubmittedEmail] = useState("");
  const [step, setStep] = useState<"request" | "sent">("request");
  const [emailError, setEmailError] = useState<string | null>(null);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [isSubmitting, setIsSubmitting] = useState(false);
  const [resendCooldown, setResendCooldown] = useState(0);
  const [resendNotice, setResendNotice] = useState<string | null>(null);

  const apiUrl = process.env.NEXT_PUBLIC_API_URL || "http://localhost:5000";

  useEffect(() => {
    if (resendCooldown <= 0) return;
    const timer = setTimeout(() => setResendCooldown((c) => c - 1), 1000);
    return () => clearTimeout(timer);
  }, [resendCooldown]);

  const sendResetRequest = async (targetEmail: string): Promise<boolean> => {
    setSubmitError(null);
    setIsSubmitting(true);

    try {
      const response = await fetch(`${apiUrl}/api/auth/forgot-password`, {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ email: targetEmail.trim() }),
      });

      if (!response.ok) {
        const data = await response.json().catch(() => null);
        setSubmitError(data?.message || "Unable to send reset instructions. Please try again.");
        return false;
      }

      return true;
    } catch {
      setSubmitError("Network error: Could not reach the server. Please try again.");
      return false;
    } finally {
      setIsSubmitting(false);
    }
  };

  const handleSubmit = async (e: FormEvent<HTMLFormElement>) => {
    e.preventDefault();
    setEmailError(null);
    setSubmitError(null);

    const trimmed = email.trim();
    if (!trimmed) {
      setEmailError("Email address is required.");
      return;
    }
    if (!isValidEmail(trimmed)) {
      setEmailError("Enter a valid email address.");
      return;
    }

    const ok = await sendResetRequest(trimmed);
    if (ok) {
      setSubmittedEmail(trimmed);
      setStep("sent");
      setResendCooldown(30);
      setResendNotice(null);
    }
  };

  const handleResend = async () => {
    if (isSubmitting || resendCooldown > 0 || !submittedEmail) return;
    setResendNotice(null);
    const ok = await sendResetRequest(submittedEmail);
    if (ok) {
      setResendCooldown(30);
      setResendNotice("A new reset email has been requested.");
    }
  };

  return (
    <AuthSplitLayout>
      <div className="mb-6 lg:hidden">
        <span className="text-lg font-bold text-[#0F292E]">OnboardFlow</span>
      </div>

      {step === "request" ? (
        <div>
          <h2 className="text-2xl font-bold text-slate-900">
            Forgot your password?
          </h2>
          <p className="text-sm text-slate-500 mt-1.5">
            Enter your account email and we&apos;ll send reset instructions.
          </p>

          <form onSubmit={handleSubmit} noValidate className="mt-6 space-y-4">
            <div>
              <label
                htmlFor="forgot-email"
                className="block text-xs font-medium text-slate-600 mb-1"
              >
                Email address
              </label>
              <input
                id="forgot-email"
                type="email"
                autoComplete="email"
                value={email}
                placeholder="nimali@example.com"
                onChange={(e) => {
                  setEmail(e.target.value);
                  if (emailError) setEmailError(null);
                  if (submitError) setSubmitError(null);
                }}
                className={`w-full px-3.5 py-2.5 rounded-lg border text-slate-900 text-sm focus:outline-none focus:ring-2 focus:ring-[#0D7A78] focus:border-transparent transition-all ${
                  emailError
                    ? "border-red-400 bg-red-50"
                    : "border-slate-200 bg-slate-50"
                }`}
              />
              {emailError && (
                <p role="alert" className="text-red-500 text-xs mt-1">
                  {emailError}
                </p>
              )}
            </div>

            {submitError && (
              <div
                role="alert"
                className="bg-[#FDF2F2] border border-red-200 rounded-lg p-3 text-xs text-red-700"
              >
                {submitError}
              </div>
            )}

            <div className="pt-1 space-y-2.5">
              <button
                type="submit"
                disabled={isSubmitting}
                className="w-full bg-[#0D7A78] hover:bg-[#0b6c6a] text-white py-2.5 px-4 rounded-lg font-semibold text-sm flex items-center justify-center gap-2 disabled:opacity-70 transition-colors"
              >
                {isSubmitting ? "Sending reset link..." : "Send reset link"}
              </button>

              <Link
                href={backToSignInHref}
                className="w-full inline-flex items-center justify-center bg-slate-100 hover:bg-slate-200 text-slate-700 border border-slate-200 py-2.5 px-4 rounded-lg font-medium text-sm transition-colors"
              >
                Back to sign in
              </Link>
            </div>
          </form>
        </div>
      ) : (
        <div>
          <h2 className="text-2xl font-bold text-slate-900">
            Check your inbox
          </h2>
          <p className="text-sm text-slate-500 mt-1.5">
            If an account exists for{" "}
            <span className="font-medium text-slate-700">{submittedEmail}</span>,
            a reset link will arrive shortly.
          </p>

          <div className="mt-5 rounded-lg border border-teal-200 bg-[#E6F5F3] p-4 text-xs text-teal-900 space-y-1">
            <p className="font-semibold text-[#0D7A78]">
              Check spam and junk folders
            </p>
            <p className="text-slate-600">
              The link expires after 30 minutes and can only be used once.
            </p>
          </div>

          {submitError && (
            <div
              role="alert"
              className="mt-4 bg-[#FDF2F2] border border-red-200 rounded-lg p-3 text-xs text-red-700"
            >
              {submitError}
            </div>
          )}

          {resendNotice && (
            <div className="mt-4 bg-emerald-50 border border-emerald-200 rounded-lg p-3 text-xs text-emerald-700">
              {resendNotice}
            </div>
          )}

          <div className="mt-6 space-y-2.5">
            <button
              type="button"
              onClick={handleResend}
              disabled={isSubmitting || resendCooldown > 0}
              className="w-full bg-white hover:bg-slate-50 text-slate-700 border border-slate-200 py-2.5 px-4 rounded-lg font-medium text-sm transition-colors disabled:opacity-60 disabled:cursor-not-allowed"
            >
              {isSubmitting
                ? "Sending..."
                : resendCooldown > 0
                  ? `Resend email (${resendCooldown}s)`
                  : "Resend email"}
            </button>

            <Link
              href={backToSignInHref}
              className="w-full inline-flex items-center justify-center bg-[#0D7A78] hover:bg-[#0b6c6a] text-white py-2.5 px-4 rounded-lg font-semibold text-sm transition-colors"
            >
              Back to sign in
            </Link>
          </div>
        </div>
      )}
    </AuthSplitLayout>
  );
}

export default function ForgotPasswordPage() {
  return (
    <Suspense
      fallback={
        <div className="min-h-screen bg-white flex items-center justify-center text-sm text-slate-500">
          Loading...
        </div>
      }
    >
      <ForgotPasswordContent />
    </Suspense>
  );
}
