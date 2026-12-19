import type { RouteObject } from 'react-router';
import { ChangePasswordPage } from './ChangePasswordPage';
import { HomePage } from './HomePage';
import { modules } from './modules';
import { NotFoundPage } from './NotFoundPage';
import { RequireSession } from './RequireSession';
import { SignInPage } from './SignInPage';

/** The app's pages: sign-in, and behind it the start page, the account and every module's pages. */
export const routes: RouteObject[] = [
  { path: '/sign-in', element: <SignInPage /> },
  {
    path: '/',
    element: <RequireSession />,
    children: [
      { index: true, element: <HomePage /> },
      { path: 'account/password', element: <ChangePasswordPage /> },
      ...modules.map((module) => ({ path: module.basePath.replace(/^\//, ''), children: module.routes })),
      { path: '*', element: <NotFoundPage /> },
    ],
  },
];
