"use client";

import { useEffect } from "react";
import { useRouter } from "next/navigation";
import LoginPage from "./login/page";
import DashboardPage from "./dashboard/page";
import { useAuth } from "@/features/auth/hooks/useAuth";

export default function Home() {
  const router = useRouter();
  const { user, token, isLoading, isAuthenticated } = useAuth();

  const isClient = user?.role === "Client";

  useEffect(() => {
    if (!isLoading && isClient) {
      router.replace(isAuthenticated ? "/your-onboarding" : "/client/login");
    }
  }, [isAuthenticated, isClient, isLoading, router]);

  if (isLoading || isClient) {
    return (
      <div className="min-h-screen bg-[#0d272d] flex items-center justify-center">
        <div className="animate-spin rounded-full h-8 w-8 border-t-2 border-b-2 border-emerald-400"></div>
      </div>
    );
  }

  return token && isAuthenticated ? <DashboardPage /> : <LoginPage />;
}
