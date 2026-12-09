"use client";

import { useSyncExternalStore, useCallback } from "react";
import { useRouter } from "next/navigation";
import { UserProfile } from "../types/auth.types";

export function getInitials(name?: string): string {
  if (!name) return "??";
  const parts = name.trim().split(/\s+/);
  if (parts.length === 1) {
    return parts[0].substring(0, 2).toUpperCase();
  }
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase();
}

function subscribe(callback: () => void) {
  window.addEventListener("storage", callback);
  return () => window.removeEventListener("storage", callback);
}

const emptySubscribe = () => () => {};

function isTokenExpired(token: string): boolean {
  try {
    const payload = token.split(".")[1];
    if (!payload) return true;

    const normalizedPayload = payload.replace(/-/g, "+").replace(/_/g, "/");
    const decodedPayload = atob(
      normalizedPayload.padEnd(Math.ceil(normalizedPayload.length / 4) * 4, "=")
    );
    const claims: unknown = JSON.parse(decodedPayload);

    return (
      typeof claims !== "object" ||
      claims === null ||
      !("exp" in claims) ||
      typeof claims.exp !== "number" ||
      claims.exp <= Date.now() / 1000
    );
  } catch {
    return true;
  }
}

export function useAuth() {
  const router = useRouter();

  const isMounted = useSyncExternalStore(
    emptySubscribe,
    () => true,
    () => false
  );

  const token = useSyncExternalStore(
    subscribe,
    () => localStorage.getItem("onboardflow_token"),
    () => null
  );

  const userString = useSyncExternalStore(
    subscribe,
    () => localStorage.getItem("onboardflow_user"),
    () => null
  );

  let user: UserProfile | null = null;
  if (userString) {
    try {
      user = JSON.parse(userString);
    } catch {
      user = null;
    }
  }

  const isClient = user?.role === "Client";
  const isAuthenticated = !!token && !!user && !isTokenExpired(token);
  const logout = useCallback(() => {
    const loginPath = isClient ? "/client/login" : "/login";
    localStorage.removeItem("onboardflow_token");
    localStorage.removeItem("onboardflow_user");
    document.cookie = "onboardflow_token=; path=/; max-age=0";
    document.cookie = "onboardflow_role=; path=/; max-age=0";
    window.dispatchEvent(new Event("storage"));
    router.push(loginPath);
  }, [isClient, router]);

  return {
    user,
    token,
    isLoading: !isMounted,
    logout,
    initials: getInitials(user?.fullName),
    isAuthenticated,
  };
}
