import { Navigate } from 'react-router';
import type { ModuleManifest } from '@/shared/modules';
import { Roles } from '@/shared/roles';
import { RehirePage } from './pages/rehire/RehirePage';
import { EmploymentStatusPage } from './pages/status/EmploymentStatusPage';
import { HirePage } from './pages/hiring/HirePage';
import { SeparationPage } from './pages/separation/SeparationPage';
import { AssignmentHistoryPage } from './pages/assignment-history/AssignmentHistoryPage';
import { EmployeeDetailsPage } from './pages/employee-details/EmployeeDetailsPage';
import en from './locales/en.json';
import tr from './locales/tr.json';

/**
 * Human resources (Hire to Retire): gmgunel.
 *
 * Add each page to routes and its link to menu. Pages go in pages/, one folder per screen with its tests, and every
 * text goes into both locales. docs/frontend-guide.md has the rules; modules/manufacturing has an example to copy.
 */
const hr: ModuleManifest = {
  id: 'hr',
  basePath: '/hr',
  title: 'title',
  menuRoles: [Roles.HR, Roles.Admin],
  menu: [
    { path: 'employee-details', label: 'employeeDetails.title' },
    { path: 'hire', label: 'hire.title' },
    { path: 'rehire', label: 'rehire.title' },
    { path: 'employments/status', label: 'employmentStatus.title' },
    { path: 'assignment-history', label: 'assignmentHistory.title' },
    { path: 'separation', label: 'separation.title' },
  ],
  routes: [
    { path: 'employee-details', element: <EmployeeDetailsPage /> },
    { path: 'hire', element: <HirePage /> },
    { path: 'rehire', element: <RehirePage /> },
    { path: 'employments/status', element: <EmploymentStatusPage /> },
    { path: 'assignment-history', element: <AssignmentHistoryPage /> },
    { path: 'assignments', element: <Navigate to="../assignment-history" replace /> }, // retired development preview bookmark
    { path: 'separation', element: <SeparationPage /> },
  ],
  texts: { en, tr },
};

export default hr;
