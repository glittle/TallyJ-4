<script setup lang="ts">
import TurnstileWidget from "@/components/auth/TurnstileWidget.vue";
import { useNotifications } from "@/composables/useNotifications";
import { TurnstileAction } from "@/domain/turnstile";
import type { TurnstileDecision } from "@/composables/useTurnstile";
import { ArrowLeft } from "@element-plus/icons-vue";
import type { FormInstance, FormRules } from "element-plus";
import { nextTick, onBeforeUnmount, onMounted, reactive, ref } from "vue";
import { useI18n } from "vue-i18n";
import { useRoute, useRouter } from "vue-router";
import { getApiPublicElections } from "@/api/gen/configService";
import { getGuestTellerRedirectPath } from "@/domain/guestTellerAccess";
import type { ElectionStage } from "@/domain/electionStages";
import { parseTellerJoinRoute } from "@/utils/tellerJoinUrl";
import { resolveUserFacingApiError } from "@/utils/errorHandler";
import { electionService } from "../services/electionService";
import { signalrService } from "../services/signalrService";
import { useAuthStore } from "../stores/authStore";

interface AvailableElection {
  electionGuid: string;
  name: string;
  dateOfElection?: string;
  electionType?: string;
}

const { t } = useI18n();
const router = useRouter();
const route = useRoute();
const { showSuccessMessage, showErrorMessage } = useNotifications();
const authStore = useAuthStore();

const joinFormRef = ref<FormInstance>();
const turnstileRef = ref<{
  tokenForSubmit: () => Promise<TurnstileDecision>;
  reset: () => void;
  whenAutoJoin: () => Promise<"go" | "stop">;
} | null>(null);
const loading = ref(false);
const loadingElections = ref(false);
const elections = ref<AvailableElection[]>([]);
const prefilledFromUrl = ref(false);

const joinForm = reactive({
  electionGuid: "",
  accessCode: "",
});

const rules: FormRules = {
  electionGuid: [
    {
      required: true,
      message: t("auth.tellerJoin.electionRequired"),
      trigger: "change",
    },
  ],
  accessCode: [
    {
      required: true,
      message: t("auth.tellerJoin.accessCodeRequired"),
      trigger: "blur",
    },
  ],
};

function normalizeGuid(guid: string): string {
  return guid.toLowerCase();
}

function removeElectionFromList(electionGuid: string) {
  const normalized = normalizeGuid(electionGuid);
  elections.value = elections.value.filter(
    (e) => normalizeGuid(e.electionGuid) !== normalized,
  );

  if (
    joinForm.electionGuid &&
    normalizeGuid(joinForm.electionGuid) === normalized
  ) {
    joinForm.electionGuid = "";
  }
}

async function fetchAvailableElections() {
  loadingElections.value = true;
  try {
    const response = await getApiPublicElections();
    const previousSelection = joinForm.electionGuid;
    elections.value = (response.data?.data ?? []) as AvailableElection[];

    if (
      previousSelection &&
      !elections.value.some(
        (e) =>
          normalizeGuid(e.electionGuid) === normalizeGuid(previousSelection),
      )
    ) {
      joinForm.electionGuid = "";
    }

    selectIfSingleElection();
  } catch (error) {
    console.error("Failed to fetch elections:", error);
  } finally {
    loadingElections.value = false;
  }
}

async function setupPublicHub() {
  try {
    const connection = await signalrService.connectToPublicHub();
    await signalrService.joinPublicGroup();
    connection.on(
      "ElectionListUpdated",
      (electionGuid?: string, guestAccessOpen?: boolean) => {
        if (electionGuid && guestAccessOpen === false) {
          removeElectionFromList(electionGuid);
        }
        void fetchAvailableElections();
      },
    );
  } catch (error) {
    console.error("Failed to connect to public hub for teller join:", error);
  }
}

async function cleanupPublicHub() {
  try {
    await signalrService.leavePublicGroup();
    await signalrService.disconnect("/hubs/public");
  } catch (error) {
    console.error("Failed to disconnect public hub:", error);
  }
}

let allowAutoJoin = true;

const handleJoin = async () => {
  console.log("Joining election...", joinFormRef.value);
  allowAutoJoin = false;
  if (loading.value || !joinFormRef.value) {
    return;
  }

  loading.value = true;
  let turnstileToken: string | undefined;
  try {
    const valid = await new Promise<boolean>((resolve) => {
      void joinFormRef.value?.validate((ok) => resolve(ok));
    });
    if (!valid) {
      return;
    }

    const decision = await turnstileRef.value?.tokenForSubmit();
    if (decision && !decision.proceed) {
      showErrorMessage(t(decision.messageKey));
      return;
    }
    turnstileToken = decision?.token;

    const result = await authStore.tellerLogin(
      joinForm.electionGuid,
      joinForm.accessCode,
      ...(turnstileToken ? [turnstileToken] : []),
    );

    showSuccessMessage(t("auth.tellerJoin.joinSuccess"));

    let redirectPath = `/elections/${result.electionGuid}`;
    try {
      const election = await electionService.getById(result.electionGuid);
      const stage = (election.electionStage ?? "SettingUp") as ElectionStage;
      redirectPath = getGuestTellerRedirectPath(result.electionGuid, stage);
    } catch {
      // Ignore stage lookup failures; router guard will redirect if needed.
    }
    router.push(redirectPath);
  } catch (error) {
    console.error("Teller join failed:", error);
    showErrorMessage(
      resolveUserFacingApiError(error, t("auth.tellerJoin.invalidElection")),
    );
  } finally {
    if (turnstileToken) {
      turnstileRef.value?.reset();
    }
    loading.value = false;
  }
};

function formatDate(date?: string) {
  if (!date) {
    return "";
  }
  return new Date(date).toLocaleDateString();
}

// add handler so if ESC is pressed, we go back to landing page
const handleKeydown = (event: KeyboardEvent) => {
  if (event.key === "Escape") {
    router.push("/");
  }
};

const selectIfSingleElection = () => {
  if (elections.value.length === 1) {
    joinForm.electionGuid = elections.value[0]!.electionGuid;
  }
};

onMounted(async () => {
  if (route.query.electionClosed === "1") {
    showSuccessMessage(t("auth.tellerJoin.electionClosed"));
    void router.replace({ query: {} });
  }

  const { electionGuid, accessCode } = parseTellerJoinRoute(route);

  if (electionGuid || accessCode) {
    prefilledFromUrl.value = Boolean(electionGuid && accessCode);

    if (accessCode) {
      joinForm.accessCode = accessCode;
    }
    if (electionGuid) {
      joinForm.electionGuid = electionGuid;
    }
  }

  await Promise.all([fetchAvailableElections(), setupPublicHub()]);

  if (prefilledFromUrl.value && electionGuid) {
    // Prefill from share link, then join once a token exists. Do not time out
    // and do not show an error while the teller is still waiting on the check.
    joinForm.electionGuid = electionGuid;
    await nextTick();
    const ready = await turnstileRef.value?.whenAutoJoin();
    if (allowAutoJoin && ready === "go") {
      await handleJoin();
    }
  }

  globalThis.addEventListener("keydown", handleKeydown);
});

onBeforeUnmount(() => {
  globalThis.removeEventListener("keydown", handleKeydown);
  void cleanupPublicHub();
});
</script>

<template>
  <div class="login-page">
    <div class="login-wrapper">
      <el-button link class="back-nav" @click="router.push('/')">
        <el-icon><ArrowLeft /></el-icon>
        {{ t("common.back") }}
      </el-button>
      <el-card class="login-card">
        <template #header>
          <div class="login-header">
            <h2>{{ t("auth.tellerJoin.title") }}</h2>
            <p class="mode-hint">{{ t("auth.tellerJoin.description") }}</p>
          </div>
        </template>

        <div v-if="loadingElections" class="loading-elections">
          <el-skeleton :rows="3" animated />
        </div>

        <div
          v-else-if="elections.length === 0 && !prefilledFromUrl"
          class="no-elections"
        >
          <el-empty :description="t('auth.tellerJoin.noElections')" />
        </div>

        <el-form
          v-else
          ref="joinFormRef"
          :model="joinForm"
          :rules="rules"
          label-position="top"
          @keyup.enter="handleJoin"
        >
          <el-form-item
            :label="t('auth.tellerJoin.selectElection')"
            prop="electionGuid"
          >
            <select
              v-model="joinForm.electionGuid"
              size="9"
              class="electionSelect"
            >
              <option
                v-for="election in elections"
                :key="election.electionGuid"
                :value="election.electionGuid"
              >
                {{ election.name
                }}{{
                  election.dateOfElection
                    ? " - " + formatDate(election.dateOfElection)
                    : ""
                }}
              </option>
            </select>
          </el-form-item>

          <el-form-item
            :label="t('auth.tellerJoin.accessCodeLabel')"
            prop="accessCode"
          >
            <el-input
              v-model="joinForm.accessCode"
              :placeholder="t('auth.tellerJoin.accessCodePlaceholder')"
              type="text"
            />
          </el-form-item>

          <TurnstileWidget
            ref="turnstileRef"
            :action="TurnstileAction.tellerJoin"
          />

          <div class="login-actions">
            <el-button
              type="primary"
              :loading="loading"
              :disabled="loading"
              class="submit-btn"
              @click="handleJoin"
            >
              {{ t("auth.tellerJoin.joinButton") }}
            </el-button>
          </div>
        </el-form>
      </el-card>
    </div>
  </div>
</template>

<style lang="less">
.login-page {
  display: flex;
  justify-content: center;
  padding-top: 20px;

  .login-wrapper {
    width: 100%;
    max-width: 500px;
    display: flex;
    flex-direction: column;
  }

  .back-nav {
    align-self: flex-start;
    margin-bottom: 12px;
    font-size: 1rem;
    padding: 0;
  }

  .login-card {
    width: 100%;
    border-radius: 12px;
  }

  .login-header {
    text-align: center;
  }

  .login-header h2 {
    margin: 0;
    color: var(--color-text-primary);
  }

  .electionSelect {
    width: 100%;
    border: 1px solid var(--el-border-color);
    border-radius: 4px;
    option {
      padding: 0.5em;
    }
  }

  .mode-hint {
    margin-top: 10px;
    color: var(--color-text-secondary);
    font-size: 0.9rem;
  }

  .loading-elections {
    padding: 20px 0;
  }

  .no-elections {
    padding: 20px 0;
  }

  .login-actions {
    margin-top: 30px;
    display: flex;
    flex-direction: column;
    gap: 10px;
  }

  .submit-btn {
    width: 100%;
  }
}
</style>
