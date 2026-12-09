import { NextResponse } from 'next/server';
import type { NextRequest } from 'next/server';

export function middleware(request: NextRequest) {
  const { pathname } = request.nextUrl;
  const token = request.cookies.get('onboardflow_token')?.value;
  const role = request.cookies.get('onboardflow_role')?.value;

  const isClientLogin = pathname === '/client/login';
  const isClientWorkspace =
    pathname === '/your-onboarding' ||
    pathname === '/client' ||
    (pathname.startsWith('/client/') && !isClientLogin);
  const isExactOrNested = (route: string) =>
    pathname === route || pathname.startsWith(`${route}/`);
  const isAdministratorWorkspace = [
    '/admin',
    '/approval-workflows',
    '/checklists',
    '/client-organisations',
    '/organisations',
    '/users',
    '/manage-user',
    '/workspace',
  ].some(isExactOrNested);
  const isSharedManagerCaseDetail =
    /^\/manager\/cases\/[^/]+$/.test(pathname) &&
    pathname !== '/manager/cases/create';
  const isManagerWorkspace =
    pathname === '/overview' ||
    (pathname.startsWith('/manager') && !isSharedManagerCaseDetail);
  const isReviewerWorkspace =
    isExactOrNested('/review-queue') || isExactOrNested('/reviewer');
  const isStaffCaseWorkspace =
    isExactOrNested('/cases') || isExactOrNested('/onboarding-cases');
  const isStaffDashboard = isExactOrNested('/dashboard');
  const isStaffWorkspace =
    isAdministratorWorkspace ||
    isManagerWorkspace ||
    isReviewerWorkspace ||
    isStaffCaseWorkspace ||
    isStaffDashboard;
  const isAuthRoute = pathname.startsWith('/login') || isClientLogin;
  const isProtectedWorkspace =
    isStaffWorkspace || isClientWorkspace || isSharedManagerCaseDetail;

  if (isClientLogin) {
    if (token && role === 'Client') {
      return NextResponse.redirect(new URL('/your-onboarding', request.url));
    }

    if (
      token &&
      ['Administrator', 'OnboardingManager', 'Reviewer'].includes(role ?? '')
    ) {
      return NextResponse.redirect(new URL('/dashboard', request.url));
    }

    return NextResponse.next();
  }

  // 1. Unauthenticated users visiting protected pages -> Redirect to /login or /client/login
  if (isProtectedWorkspace && !token) {
    const loginUrl = new URL(isClientWorkspace ? '/client/login' : '/login', request.url);
    return NextResponse.redirect(loginUrl);
  }

  if (isClientWorkspace && role !== 'Client') {
    return NextResponse.redirect(new URL('/unauthorized', request.url));
  }

  if (isAdministratorWorkspace && role !== 'Administrator') {
    return NextResponse.redirect(new URL('/unauthorized', request.url));
  }

  if (
    isManagerWorkspace &&
    role !== 'Administrator' &&
    role !== 'OnboardingManager'
  ) {
    return NextResponse.redirect(new URL('/unauthorized', request.url));
  }

  if (isReviewerWorkspace && role !== 'Reviewer') {
    return NextResponse.redirect(new URL('/unauthorized', request.url));
  }

  if (
    (isStaffCaseWorkspace || isStaffDashboard) &&
    role !== 'Administrator' &&
    role !== 'OnboardingManager' &&
    role !== 'Reviewer'
  ) {
    return NextResponse.redirect(new URL('/unauthorized', request.url));
  }

  // 2. Already authenticated users visiting login -> Redirect to workspace
  if (isAuthRoute && token) {
    if (role === 'Client') {
      return NextResponse.redirect(new URL('/your-onboarding', request.url));
    }

    const dashboardUrl = new URL('/dashboard', request.url);
    return NextResponse.redirect(dashboardUrl);
  }

  if (pathname === '/' && token && role === 'Client') {
    return NextResponse.redirect(new URL('/your-onboarding', request.url));
  }

  return NextResponse.next();
}

export const config = {
  matcher: [
    '/admin/:path*',
    '/approval-workflows',
    '/approval-workflows/:path*',
    '/checklists/:path*',
    '/dashboard/:path*',
    '/manager/:path*',
    '/onboarding-cases/:path*',
    '/review-queue',
    '/review-queue/:path*',
    '/reviewer/:path*',
    '/client/:path*',
    '/client',
    '/client-organisations/:path*',
    '/client-organisations',
    '/organisations/:path*',
    '/organisations',
    '/users/:path*',
    '/users',
    '/manage-user',
    '/workspace/:path*',
    '/cases/:path*',
    '/overview',
    '/',
    '/your-onboarding',
    '/login',
  ],
};
