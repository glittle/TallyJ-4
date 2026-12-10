<template>
  <div class="edit-election-page">
    <div v-if="loading" class="loading-container">
      <el-skeleton :rows="5" animated />
    </div>

    <el-card v-else-if="election">
      <el-form
        ref="formRef"
        :model="form"
        :rules="rules"
        label-width="200px"
        label-position="left"
        :hide-required-asterisk="false"
      >
        <ElectionFormTabs
          v-model="form"
          :available-elections="availableElections"
          :ballot-count="ballotCount"
          :form-ref="formRef"
          :paid-channel-block-reason="election.paidChannelBlockReason"
          :paid-sends-used="election.paidSendsUsed"
          :paid-send-allowance="election.paidSendAllowance"
          :eligible-receiver-count="eligibleReceiverCount"
          :host-supports-online-voting="hostSupportsOnlineVoting"
          :online-voting-suspended="election.onlineVotingSuspended === true"
        />

        <el-form-item style="margin-top: 20px">
          <el-button type="primary" :loading="submitting" @click="submitForm">
            {{ $t("common.save") }}
          </el-button>
          <el-button @click="cancel">
            {{ $t("common.cancel") }}
          </el-button>
        </el-form-item>
      </el-form>

      <ElectionAdminsSection :election-guid="electionGuid" />
    </el-card>

    <el-empty v-else :description="$t('elections.notFound')" />
  </div>
</template>

<script setup lang="ts">
import { useApiErrorHandler } from "@/composables/useApiErrorHandler";
import { useOnlineVotingGate } from "@/composables/useOnlineVotingGate";
import { useNotifications } from "@/composables/useNotifications";
import { type FormInstance, type FormRules } from "element-plus";
import { computed, onMounted, reactive, ref } from "vue";
import { useI18n } from "vue-i18n";
import { useRoute, useRouter } from "vue-router";
import ElectionAdminsSection from "../../components/elections/ElectionAdminsSection.vue";
import ElectionFormTabs from "../../components/elections/ElectionFormTabs.vue";
import { onlineVotingService } from "../../services/onlineVotingService";
import { useElectionStatsStore } from "../../stores/electionStatsStore";
import { useElectionStore } from "../../stores/electionStore";
import type { LinkedElectionOption, UpdateElectionDto } from "../../types";
import {
  applyServerFieldErrors,
  mapServerValidationErrors,
} from "@/utils/formServerErrors";
import { tellerPasscodeLengthError } from "@/domain/tellerPasscode";
import { expectedPhoneRegionsRule } from "@/utils/expectedPhoneRegions";

const router = useRouter();
const route = useRoute();
const { t } = useI18n();
const electionStore = useElectionStore();
const electionStatsStore = useElectionStatsStore();
const { showSuccessMessage } = useNotifications();
const { handleApiError } = useApiErrorHandler();

const electionGuid = route.params.id as string;
const formRef = ref<FormInstance>();
const submitting = ref(false);
const loading = computed(
  () => electionStore.loading || electionStatsStore.loading,
);
const election = computed(() => electionStore.currentElection);
const { capabilitiesLoaded, serverSupportsOnlineVoting, ensureLoaded } =
  useOnlineVotingGate();
const hostSupportsOnlineVoting = computed(
  () => !capabilitiesLoaded.value || serverSupportsOnlineVoting.value,
);
const ballotCount = computed(
  () => electionStatsStore.getCached(electionGuid)?.ballotCount,
);
const availableElections = ref<LinkedElectionOption[]>([]);
/** Null until the eligible-receiver count has loaded. */
const eligibleReceiverCount = ref<number | null>(null);

// `let` is required here so the Vue compiler does not emit
// "`v-model` cannot update a `const` reactive binding" for <ElectionFormTabs v-model="form">
// eslint-disable-next-line prefer-const
let form = reactive<UpdateElectionDto>({
  name: "",
  dateOfElection: undefined,
  electionType: undefined,
  numberToElect: undefined,
  convenor: undefined,
  electionMode: undefined,
  numberExtra: undefined,
  showFullReport: undefined,
  listForPublic: undefined,
  showAsTest: undefined,
  useOnlineVoting: undefined,
  onlineWhenOpen: undefined,
  onlineWhenClose: undefined,
  electionPasscode: undefined,
  linkedElectionGuid: undefined,
  linkedElectionKind: undefined,
  useCallInButton: undefined,
  hidePreBallotPages: undefined,
  maskVotingMethod: undefined,
  guestTellersCanAddPeople: undefined,
  onlineSelectionProcess: undefined,
  emailFromAddress: undefined,
  emailFromName: undefined,
  emailText: undefined,
  emailSubject: undefined,
  smsText: undefined,
  customMethods: undefined,
  votingMethods: undefined,
  flags: undefined,
  expectedPhoneRegions: undefined,
});

const rules = reactive<FormRules>({
  name: [
    {
      required: true,
      message: t("elections.form.nameRequired"),
      trigger: ["blur", "input"],
    },
  ],
  numberToElect: [
    {
      required: true,
      message: t("elections.form.numberToElectRequired"),
      trigger: "blur",
    },
  ],
  dateOfElection: [
    {
      required: true,
      message: t("elections.form.dateRequired"),
      trigger: "change",
    },
  ],
  emailFromAddress: [
    {
      type: "email",
      message: t("elections.form.emailInvalid"),
      trigger: "blur",
    },
  ],
  electionPasscode: [
    {
      validator: (_rule, value, callback) => {
        if (
          tellerPasscodeLengthError(value, election.value?.electionPasscode) ===
          "too-short"
        ) {
          callback(new Error(t("elections.form.electionPasscodeMinLength")));
          return;
        }
        callback();
      },
      trigger: "blur",
    },
  ],
  expectedPhoneRegions: [expectedPhoneRegionsRule(t)],
});

onMounted(async () => {
  void ensureLoaded();
  try {
    await Promise.all([
      electionStore.fetchElectionById(electionGuid),
      electionStatsStore.fetchStats(electionGuid),
      electionStore.fetchElections(),
      loadEligibleReceiverCount(),
    ]);
    availableElections.value =
      electionStore.elections?.filter((e) => e.electionGuid !== electionGuid) ||
      [];

    if (election.value) {
      Object.assign(form, {
        name: election.value.name,
        dateOfElection: election.value.dateOfElection,
        electionType: election.value.electionType,
        numberToElect: election.value.numberToElect,
        convenor: election.value.convenor,
        electionMode: election.value.electionMode,
        numberExtra: election.value.numberExtra,
        showFullReport: election.value.showFullReport,
        listForPublic: election.value.listForPublic,
        showAsTest: election.value.showAsTest,
        useOnlineVoting: election.value.useOnlineVoting ?? false,
        onlineWhenOpen: election.value.onlineWhenOpen,
        onlineWhenClose: election.value.onlineWhenClose,
        electionPasscode: election.value.electionPasscode,
        linkedElectionGuid: election.value.linkedElectionGuid,
        linkedElectionKind: election.value.linkedElectionKind,
        useCallInButton: election.value.useCallInButton,
        hidePreBallotPages: election.value.hidePreBallotPages,
        maskVotingMethod: election.value.maskVotingMethod,
        guestTellersCanAddPeople:
          election.value.guestTellersCanAddPeople ?? false,
        onlineSelectionProcess: election.value.onlineSelectionProcess ?? "A",
        emailFromAddress: election.value.emailFromAddress,
        emailFromName: election.value.emailFromName,
        emailText: election.value.emailText,
        emailSubject: election.value.emailSubject,
        smsText: election.value.smsText,
        customMethods: election.value.customMethods,
        votingMethods: election.value.votingMethods,
        flags: election.value.flags,
        expectedPhoneRegions: election.value.expectedPhoneRegions ?? undefined,
      });
    }
  } catch (error) {
    handleApiError(error);
  }
});

/**
 * The online people list is CanReceiveVotes only. A failed load stays
 * null, so the list-mode warning stays off.
 */
async function loadEligibleReceiverCount() {
  try {
    const people = await onlineVotingService.getVotablePeople(electionGuid);
    eligibleReceiverCount.value = people.length;
  } catch {
    eligibleReceiverCount.value = null;
  }
}

async function submitForm() {
  if (!formRef.value) {
    return;
  }

  try {
    await formRef.value.validate();
  } catch {
    // Validation failed - errors are displayed in the form
    return;
  }

  submitting.value = true;
  try {
    await electionStore.updateElection(electionGuid, form);
    showSuccessMessage(t("elections.updateSuccess"));
    router.push(`/elections/${electionGuid}`);
  } catch (error: any) {
    // hey-api throwOnError throws the parsed body, not an axios response.
    if (error?.status === 400 && error?.errors) {
      const validationErrors = error.errors;
      applyServerFieldErrors(
        formRef.value,
        mapServerValidationErrors(validationErrors),
      );
    } else {
      handleApiError(error);
    }
  } finally {
    submitting.value = false;
  }
}

function cancel() {
  router.push(`/elections/${electionGuid}`);
}
</script>

<style lang="less">
.edit-election-page {
  max-width: var(--normal-max-width);
  margin: 0 auto;
}

.loading-container {
  padding: 40px;
}

.card-header h2 {
  margin: 0;
  font-size: 20px;
  color: #303133;
}
</style>
