<script setup lang="ts">
import {
  ArrowLeft,
  Document,
  Expand,
  Fold,
  HomeFilled,
  Message,
  Setting,
  User,
} from "@element-plus/icons-vue";
import { computed, defineAsyncComponent } from "vue";
import { useI18n } from "vue-i18n";
import { useRoute, useRouter } from "vue-router";
import { useAuthStore } from "../stores/authStore";
import { sameElectionGuid, useElectionStore } from "../stores/electionStore";
import SidebarStageHeader from "./nav/SidebarStageHeader.vue";
import { getBuildDate, getBuildDateBadi, VERSION } from "./version";

// Lazy load the heavy election navigation menu (many Element Plus icons + large STAGE_PAGES definition).
// This keeps the base authenticated shell smaller for tellers and admins until they actually open an election.
const StageGroupedSidebarMenu = defineAsyncComponent(
  () => import("./nav/StageGroupedSidebarMenu.vue"),
);
const { t } = useI18n();

const props = withDefaults(
  defineProps<{
    /** Docked desktop layout; show control to collapse into overlay mode. */
    canHideSidebar?: boolean;
    /** Desktop user collapsed the sidebar; show control to dock it again. */
    canDockSidebar?: boolean;
  }>(),
  {
    canHideSidebar: false,
    canDockSidebar: false,
  },
);

const emit = defineEmits<{
  "close-mobile-sidebar": [];
  "hide-sidebar": [];
  "dock-sidebar": [];
}>();

const route = useRoute();
const router = useRouter();
const electionStore = useElectionStore();
const authStore = useAuthStore();

const isSuperAdmin = computed(() => authStore.isSuperAdmin);

// Prefer reactive authStore fields over cookie reads so guest detection updates
// with the session and stays correct for the whole layout tree.
const isGuest = computed(
  () => authStore.name === "Teller" && authStore.authMethod === "AccessCode",
);

const isInElectionContext = computed(() => {
  return route.path.startsWith("/elections/") && route.params.id;
});

const electionGuid = computed(() => String(route.params.id ?? ""));

const isElectionLoaded = computed(() =>
  sameElectionGuid(
    electionStore.currentElection?.electionGuid,
    electionGuid.value,
  ),
);

const versionName = computed(() => VERSION);
const versionDate = computed(() => getBuildDate());
const versionDateBadi = computed(() => getBuildDateBadi());
const electionName = computed(() => {
  return electionStore.currentElection?.name || t("common.election");
});

const activeRoute = computed(() => {
  const path = route.path;
  if (path.startsWith("/super-admin")) {
    return "/super-admin";
  }
  if (path.startsWith("/elections")) {
    // For election pages, return the full path to highlight the current page
    return path;
  }
  return "/dashboard";
});

function handleMenuSelect() {
  // Emit event to close mobile sidebar when menu item is selected
  emit("close-mobile-sidebar");
}

function goBackToElections() {
  router.push("/elections");
  emit("close-mobile-sidebar");
}

function hideSidebar() {
  emit("hide-sidebar");
}

function dockSidebar() {
  emit("dock-sidebar");
}
</script>
<template>
  <nav
    class="app-sidebar"
    role="navigation"
    :aria-label="t('common.mainNavigation')"
  >
    <div class="logo">
      <div class="logoTop">
        <img src="/assets/logo-trans.png" :alt="$t('common.logoAlt')" />
        <h2>{{ $t("common.appTitle") }}</h2>
        <button
          v-if="props.canHideSidebar"
          type="button"
          class="sidebar-layout-btn"
          :aria-label="t('common.hideSidebar')"
          :title="t('common.hideSidebar')"
          @click="hideSidebar"
        >
          <el-icon>
            <Fold />
          </el-icon>
        </button>
        <button
          v-else-if="props.canDockSidebar"
          type="button"
          class="sidebar-layout-btn"
          :aria-label="t('common.dockSidebar')"
          :title="t('common.dockSidebar')"
          @click="dockSidebar"
        >
          <el-icon>
            <Expand />
          </el-icon>
        </button>
      </div>
      <div
        class="version-tooltip"
        :title="versionDate + ' / ' + versionDateBadi"
      >
        {{ $t("common.versionDisplay", { version: versionName }) }}
        -
        {{ versionName }}
      </div>
    </div>
    <div class="testOnlyWarning">
      {{ $t("common.testOnlyShort") }}
    </div>

    <!-- Election navigation menu -->
    <div v-if="isInElectionContext" class="election-nav">
      <div class="election-header">
        <div
          v-if="!isGuest"
          class="back-to-elections"
          @click="goBackToElections"
        >
          <el-icon>
            <ArrowLeft />
          </el-icon>
          <span>{{ $t("nav.elections") }}</span>
        </div>
        <div v-if="isElectionLoaded" class="election-title">
          <span>{{ electionName }}</span>
        </div>
      </div>

      <div v-if="!isElectionLoaded" class="election-nav-loading">
        <p class="election-nav-loading-label">{{ t("common.loading") }}</p>
        <el-skeleton :rows="6" animated />
      </div>

      <template v-else>
        <SidebarStageHeader
          v-if="!isGuest"
          :election-guid="electionGuid"
          :stage="electionStore.currentStage"
        />
        <StageGroupedSidebarMenu
          :election-guid="electionGuid"
          :current-stage="electionStore.currentStage"
          :is-guest-teller="isGuest"
          @close-mobile-sidebar="emit('close-mobile-sidebar')"
        />
      </template>
    </div>

    <!-- Main navigation menu -->
    <el-menu
      v-else
      :default-active="activeRoute"
      :router="true"
      :aria-label="t('common.mainMenu')"
      @select="handleMenuSelect"
    >
      <el-menu-item index="/dashboard" role="menuitem">
        <el-icon aria-hidden="true">
          <HomeFilled />
        </el-icon>
        <span>{{ $t("nav.dashboard") }}</span>
      </el-menu-item>

      <el-menu-item index="/audit-logs" role="menuitem">
        <el-icon aria-hidden="true">
          <Document />
        </el-icon>
        <span>{{ $t("nav.auditLogs") }}</span>
      </el-menu-item>

      <el-menu-item v-if="isSuperAdmin" index="/super-admin" role="menuitem">
        <el-icon aria-hidden="true">
          <Setting />
        </el-icon>
        <span>{{ $t("nav.superAdmin") }}</span>
      </el-menu-item>
      <el-menu-item
        v-if="isSuperAdmin"
        index="/super-admin/users"
        role="menuitem"
      >
        <el-icon aria-hidden="true">
          <User />
        </el-icon>
        <span>{{ $t("nav.superAdminUsers") }}</span>
      </el-menu-item>
      <el-menu-item
        v-if="isSuperAdmin"
        index="/super-admin/owner-reviews"
        role="menuitem"
      >
        <el-icon aria-hidden="true">
          <Document />
        </el-icon>
        <span>{{ $t("nav.superAdminOwnerReviews") }}</span>
      </el-menu-item>
      <el-menu-item
        v-if="isSuperAdmin"
        index="/super-admin/paid-sends"
        role="menuitem"
      >
        <el-icon aria-hidden="true">
          <Message />
        </el-icon>
        <span>{{ $t("nav.superAdminPaidSends") }}</span>
      </el-menu-item>
    </el-menu>

    <div class="statusDocLink">
      <a
        href="https://docs.google.com/document/d/1WXrVy2Jl3Lk-Vs1k77t2QnrrdK5zjzSeHMXnOx0Deao/edit?usp=sharing"
        target="statusDoc"
        >{{ $t("common.statusFeedbackDoc") }}</a
      >
    </div>
  </nav>
</template>

<style lang="less">
.app-sidebar {
  height: 100%;
  display: flex;
  flex-direction: column;

  .logo {
    padding: 20px;
    text-align: center;
    border-bottom: 1px solid var(--color-sidebar-border);
  }
  .logoTop {
    display: flex;
    justify-content: center;
    align-items: center;
    gap: 10px;
    position: relative;
    img {
      height: 2.5em;
    }
  }

  .sidebar-layout-btn {
    position: absolute;
    right: 0;
    top: 50%;
    transform: translateY(-50%);
    background: none;
    border: none;
    padding: 6px;
    cursor: pointer;
    border-radius: 4px;
    color: var(--color-sidebar-text);
    line-height: 1;

    &:hover,
    &:focus {
      background-color: var(--color-sidebar-hover);
      color: var(--color-sidebar-text-active);
      outline: 2px solid var(--color-primary-700);
      outline-offset: 2px;
    }
  }

  .version-tooltip {
    text-align: center;
    font-size: 0.75em;
    color: var(--color-sidebar-muted);
    margin: 4px 0 6px 0;
  }

  .logo h2 {
    color: var(--color-text-primary);
    margin: 0;
    font-size: var(--font-size-app-title);
    font-weight: var(--font-weight-app-title);
  }

  .el-menu {
    border-right: none;
    background-color: var(--color-sidebar-bg) !important;
    color: var(--color-sidebar-text) !important;
  }

  .el-menu-item {
    height: 50px;
    line-height: 50px;
  }

  .el-menu-item:hover {
    background-color: var(--color-sidebar-hover) !important;
  }

  .el-menu-item.is-active {
    background-color: var(--color-sidebar-active) !important;
    color: var(--color-sidebar-text-active) !important;
  }

  .election-nav {
    display: flex;
    flex-direction: column;
  }

  .election-nav-loading {
    padding: 16px 20px;
  }

  .election-nav-loading-label {
    margin: 0 0 8px;
    color: var(--color-sidebar-text);
    font-size: 14px;
  }

  .election-header {
    padding: 20px;
    border-bottom: 1px solid var(--color-sidebar-border);
  }

  .back-to-elections {
    display: flex;
    align-items: center;
    gap: 8px;
    padding: 8px 0;
    cursor: pointer;
    transition: color 0.2s ease;
    font-size: 14px;
    color: var(--color-sidebar-text);

    &:hover {
      color: var(--color-sidebar-text-active);
    }

    .el-icon {
      font-size: 16px;
    }
  }

  .election-title {
    margin-top: 12px;
    font-weight: 600;
    font-size: 16px;
    color: var(--color-sidebar-text-active);
    word-break: break-word;
  }

  .testOnlyWarning {
    padding: 0.25rem 0.5rem;
    margin: 0;
    max-width: 920px; /* Comfortable reading width */
    text-align: center;
    background-color: var(--color-warning-50);
    color: var(--color-warning-700);
    font-size: 1rem;
    line-height: 1.5;
    border: 2px solid var(--color-warning-500);
    border-radius: 10px;
    box-shadow: 0 4px 12px rgba(0, 0, 0, 0.08);
    font-weight: normal;
  }

  .statusDocLink {
    padding: 0 0.5em;
    text-align: center;
    margin: auto 0.5em 1em;
    background-color: var(--color-warning-50);
    color: var(--color-warning-700);
    border: 2px solid var(--color-warning-500);
    border-radius: 4px;
    font-size: 1rem;
  }
}
</style>
