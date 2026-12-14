import { createRouter, createWebHistory } from "vue-router";

import type { RouteLocationNormalized } from "vue-router";

import {
  getGuestTellerRedirectPath,
  isGuestTeller,
  isGuestTellerRouteAllowed,
} from "@/domain/guestTellerAccess";
import { syncReplayToRoute } from "@/sentry/syncReplayToRoute";
import { secureTokenService } from "../services/secureTokenService";

// PublicLayout is static - needed immediately for all public/voting routes
import PublicLayout from "../layouts/PublicLayout.vue";

// MainLayout is lazy. Tellers and officers use it. Public and voting routes use PublicLayout.
const MainLayout = () => import("../layouts/MainLayout.vue");

const routes = [
  {
    path: "/",

    component: PublicLayout,

    meta: { requiresAuth: false },

    children: [
      {
        path: "",

        name: "landing",

        component: () => import("../pages/LandingPage.vue"),
      },

      {
        path: "login",

        component: () => import("../pages/LoginPage.vue"),
      },

      {
        path: "register",

        component: () => import("../pages/RegisterPage.vue"),
      },

      {
        path: "verify-email",

        name: "verify-email",

        component: () => import("../pages/VerifyEmailPage.vue"),

        meta: { titleKey: "auth.verifyEmail.title" },
      },

      {
        path: "confirm-email-change",

        name: "confirm-email-change",

        component: () => import("../pages/ConfirmEmailChangePage.vue"),

        meta: { titleKey: "auth.confirmEmailChange.title" },
      },

      {
        path: "forgot-password",

        name: "forgot-password",

        component: () => import("../pages/ForgotPasswordPage.vue"),

        meta: { titleKey: "auth.forgotPasswordPage.title" },
      },

      {
        path: "reset-password",

        name: "reset-password",

        component: () => import("../pages/ResetPasswordPage.vue"),

        meta: { titleKey: "auth.resetPasswordPage.title" },
      },

      {
        path: "auth/google/callback",

        name: "google-callback",

        component: () => import("../pages/GoogleCallbackPage.vue"),

        meta: { titleKey: "auth.googleCallback.title" },
      },

      {
        path: "voter-auth",

        name: "voter-auth",

        component: () => import("../pages/voting/VoterAuthPage.vue"),

        meta: { titleKey: "auth.voterAuth.title" },
      },

      {
        path: "voter-elections",

        name: "voter-elections",

        component: () => import("../pages/voting/VoterElectionsPage.vue"),

        meta: { titleKey: "voting.elections.title" },
      },

      {
        path: "vote/:electionId?",

        name: "voter-ballot",

        component: () => import("../pages/voting/VoterBallotPage.vue"),

        meta: { titleKey: "auth.voterBallot.title" },
      },

      {
        path: "vote-confirmation",

        name: "voter-confirmation",

        component: () => import("../pages/voting/VoterConfirmationPage.vue"),

        meta: { titleKey: "auth.voterConfirmation.title" },
      },

      {
        path: "teller-join/:accessCode?/:electionGuid?",

        name: "teller-join",

        component: () => import("../pages/TellerJoinPage.vue"),

        meta: { titleKey: "auth.tellerJoin.title" },
      },

      {
        path: ":pathMatch(.*)*",

        name: "not-found",

        component: () => import("../pages/NotFoundPage.vue"),

        meta: { titleKey: "error.pageNotFound.title" },
      },
    ],
  },

  {
    path: "/",

    component: MainLayout,

    meta: { requiresAuth: true },

    children: [
      {
        path: "dashboard",

        component: () => import("../pages/DashboardPage.vue"),

        meta: { titleKey: "nav.dashboard" },
      },

      {
        path: "elections",

        redirect: "/dashboard",
      },

      {
        path: "elections/create",

        component: () => import("../pages/elections/CreateElectionPage.vue"),

        meta: { titleKey: "elections.createNew" },
      },

      {
        path: "elections/:id",

        component: () => import("../pages/elections/ElectionDetailPage.vue"),

        meta: { titleKey: "elections.details" },
      },

      {
        path: "elections/:id/edit",

        component: () => import("../pages/elections/EditElectionPage.vue"),

        meta: { titleKey: "elections.edit" },
      },

      {
        path: "elections/:id/people",

        component: () => import("../pages/people/PeopleManagementPage.vue"),

        meta: { titleKey: "people.management" },
      },

      {
        path: "elections/:id/people/import",

        component: () => import("../pages/people/PeopleImportPage.vue"),

        meta: { titleKey: "people.import.title" },
      },

      {
        path: "elections/:id/locations",

        component: () => import("../pages/locations/LocationsListPage.vue"),

        meta: { titleKey: "nav.votingLocations" },
      },

      {
        path: "elections/:id/tellers",

        component: () => import("../pages/tellers/TellersListPage.vue"),

        meta: { titleKey: "nav.tellers" },
      },

      {
        path: "elections/:id/frontdesk",

        component: () => import("../pages/frontdesk/FrontDeskPage.vue"),

        meta: { titleKey: "nav.frontDesk" },
      },

      {
        path: "elections/:id/ballots",

        component: () => import("../pages/ballots/BallotManagementPage.vue"),

        meta: { titleKey: "ballots.management" },
      },

      {
        // Singular "ballot" deep-link: list page with that ballot open in the drawer
        path: "elections/:id/ballot/:ballotId",

        component: () => import("../pages/ballots/BallotManagementPage.vue"),

        meta: { titleKey: "ballots.management" },
      },

      {
        path: "elections/:id/ballots/cdn-import",

        component: () => import("../pages/ballots/CdnBallotImportPage.vue"),

        meta: { titleKey: "ballots.cdnImport.title" },
      },

      {
        path: "elections/:id/ballots/:ballotId/entry",

        component: () => import("../pages/ballots/BallotEntryPage.vue"),

        meta: { titleKey: "ballots.entryPage" },
      },

      {
        path: "elections/:id/results",

        component: () => import("../pages/results/ResultsPage.vue"),

        meta: { titleKey: "results.title" },
      },

      {
        path: "elections/:id/tally",

        component: () => import("../pages/results/TallyCalculationPage.vue"),

        meta: { titleKey: "results.calculateTally" },
      },

      {
        path: "elections/:id/monitor",

        component: () => import("../pages/results/MonitoringDashboardPage.vue"),

        meta: { titleKey: "results.monitor" },
      },

      {
        path: "elections/:id/tie-management",

        component: () => import("../pages/results/TieManagementPage.vue"),

        meta: { titleKey: "results.tieManagement" },
      },

      {
        path: "elections/:id/presentation",

        component: () => import("../pages/results/PresentationViewPage.vue"),

        meta: { titleKey: "results.presentation", projector: true },
      },

      {
        path: "elections/:id/reporting",

        component: () => import("../pages/results/ReportingPage.vue"),

        meta: { titleKey: "results.reporting" },
      },

      {
        path: "profile",

        component: () => import("../pages/ProfilePage.vue"),

        meta: { titleKey: "nav.profile" },
      },

      {
        path: "audit-logs",

        component: () => import("../pages/AuditLogsPage.vue"),

        meta: { titleKey: "nav.auditLogs" },
      },

      {
        path: "super-admin",

        name: "super-admin",

        component: () => import("../pages/SuperAdminDashboardPage.vue"),

        meta: { titleKey: "nav.superAdmin", requiresSuperAdmin: true },
      },

      {
        path: "super-admin/users",

        name: "super-admin-users",

        component: () => import("../pages/SuperAdminUsersPage.vue"),

        meta: { titleKey: "nav.superAdminUsers", requiresSuperAdmin: true },
      },

      {
        path: "super-admin/paid-sends",

        name: "super-admin-paid-sends",

        component: () => import("../pages/SuperAdminPaidSendsPage.vue"),

        meta: { titleKey: "nav.superAdminPaidSends", requiresSuperAdmin: true },
      },

      {
        path: "super-admin/owner-reviews",

        name: "super-admin-owner-reviews",

        component: () => import("../pages/SuperAdminOwnerReviewsPage.vue"),

        meta: {
          titleKey: "nav.superAdminOwnerReviews",
          requiresSuperAdmin: true,
        },
      },

      {
        path: "super-admin/owner-reviews/:userId",

        name: "super-admin-owner-review",

        component: () => import("../pages/SuperAdminOwnerReviewDetailPage.vue"),

        meta: {
          titleKey: "nav.superAdminOwnerReviews",
          requiresSuperAdmin: true,
        },
      },
    ],
  },
];

// Create router instance with static routes only

export const router = createRouter({
  history: createWebHistory(import.meta.env.BASE_URL),

  routes: routes,
});

router.beforeEach(async (to: RouteLocationNormalized) => {
  // Officer login has no voter code flow. This query is the voter sign-in page.
  const loginMode = Array.isArray(to.query.mode)
    ? to.query.mode[0]
    : to.query.mode;
  const voterRoute =
    to.name === "voter-auth" ||
    to.name === "voter-elections" ||
    to.name === "voter-ballot" ||
    to.name === "voter-confirmation" ||
    (to.path === "/login" && loginMode === "voter");
  if (voterRoute) {
    const { useOnlineVotingGate } =
      await import("../composables/useOnlineVotingGate");
    const gate = useOnlineVotingGate();
    await gate.ensureLoaded();
    // A failed fetch stays unloaded and the route continues. The API
    // still refuses voter calls when this host does not offer them.
    if (
      gate.capabilitiesLoaded.value &&
      !gate.serverSupportsOnlineVoting.value
    ) {
      return { path: "/" };
    }
  }
  if (to.path === "/login" && loginMode === "voter") {
    return { name: "voter-auth" };
  }

  // Before auth awaits, so a voter page is not painted into an active replay.
  await syncReplayToRoute(to, window.__APP_CONFIG__?.env);

  const isAuthenticated = secureTokenService.isAuthenticated();

  if (to.meta.requiresAuth && !isAuthenticated) {
    return { path: "/login", query: { redirect: to.fullPath } };
  }

  const isGuest = isGuestTeller();

  if (isAuthenticated) {
    if (!isGuest) {
      // Use auth store only — do not import superAdminStore here (keeps super-admin chunk
      // out of the session for non–super-admin FullTellers / officers).
      const { useAuthStore } = await import("../stores/authStore");
      const authStore = useAuthStore();
      await authStore.ensureUserInfoLoaded();

      if (to.meta.requiresSuperAdmin && !authStore.isSuperAdmin) {
        return "/dashboard";
      }
    } else if (to.meta.requiresSuperAdmin) {
      return "/dashboard";
    }

    // A guest may stay on an allowed election path. Any other path, including
    // login, returns teller-join here, before the dashboard redirect below.
    if (isGuest) {
      const electionMatch = to.path.match(/^\/elections\/([^/]+)/);
      if (!electionMatch && !to.path.startsWith("/teller-join")) {
        return "/teller-join";
      }

      if (electionMatch) {
        const electionGuid = electionMatch[1]!;
        const { useElectionStore } = await import("../stores/electionStore");
        const electionStore = useElectionStore();

        if (electionStore.currentElection?.electionGuid !== electionGuid) {
          try {
            await electionStore.fetchElectionById(electionGuid);
          } catch {
            return "/teller-join";
          }
        }

        if (
          !isGuestTellerRouteAllowed(
            to.path,
            electionGuid,
            electionStore.currentStage,
          )
        ) {
          return getGuestTellerRedirectPath(
            electionGuid,
            electionStore.currentStage,
          );
        }
      }
    }
  }

  if (
    (to.path === "/" || to.path === "/login" || to.path === "/register") &&
    isAuthenticated
  ) {
    return "/dashboard";
  }

  return true;
});
