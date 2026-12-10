<script setup lang="ts">
import { useLocalStorage } from "@/composables/useLocalStorage";
import {
  electionSupportsKiosk,
  setElectionKioskEnabled,
} from "@/utils/votingMethodLabels";
import { paidChannelMessageKey } from "@/utils/paidChannelMessage";
import { computed, nextTick, ref, watch, type Ref } from "vue";
import type {
  CreateElectionDto,
  LinkedElectionOption,
  UpdateElectionDto,
} from "../../types";

const model = defineModel<CreateElectionDto | UpdateElectionDto>({
  required: true,
});

const props = withDefaults(
  defineProps<{
    availableElections: LinkedElectionOption[];
    formRef?: any;
    ballotCount?: number;
    /** When true (create flow), always open on the basic tab instead of the remembered one. */
    forceBasicTab?: boolean;
    paidChannelBlockReason?: string | null;
    paidSendsUsed?: number;
    paidSendAllowance?: number;
    /**
     * People who can receive votes. Null until that count is known.
     * Used only to warn when List mode cannot fill every online slot.
     */
    eligibleReceiverCount?: number | null;
    /**
     * False only after sign-in capabilities say this host has no voter login.
     * Defaults to true so a caller that has not loaded the host yet still
     * shows the online voting tab.
     */
    hostSupportsOnlineVoting?: boolean;
    /** Flagged, frozen, or owner-restricted. The switch stays visible. */
    onlineVotingSuspended?: boolean;
  }>(),
  {
    hostSupportsOnlineVoting: true,
    onlineVotingSuspended: false,
  },
);

const hostOffersOnlineVoting = computed(() => props.hostSupportsOnlineVoting);
const votingRestricted = computed(() => props.onlineVotingSuspended === true);

const paidChannelKey = computed(() =>
  paidChannelMessageKey(props.paidChannelBlockReason),
);

const hasBallotsEntered = computed(() => (props.ballotCount ?? 0) > 0);

// Create flow must open on "basic" without writing the shared edit-flow preference.
const activeTab: Ref<string> = props.forceBasicTab
  ? ref("basic")
  : useLocalStorage<string>("activeTab", "basic");

// Map tab names to their form fields
const tabFields: Record<string, string[]> = {
  basic: [
    "name",
    "dateOfElection",
    "convenor",
    "electionType",
    "electionMode",
    "showAsTest",
  ],
  rules: ["numberToElect", "numberExtra"],
  "voting-methods": ["customMethods", "votingMethods", "expectedPhoneRegions"],
  "online-voting": [
    "useOnlineVoting",
    "onlineSelectionProcess",
    "expectedPhoneRegions",
  ],
  communication: [
    "emailFromAddress",
    "emailFromName",
    "emailSubject",
    "emailText",
    "smsText",
  ],
  "display-privacy": [
    "showFullReport",
    "hidePreBallotPages",
    "maskVotingMethod",
  ],
  advanced: [
    "electionPasscode",
    "guestTellersCanAddPeople",
    "linkedElectionGuid",
    "linkedElectionKind",
    "flags",
  ],
};

async function validateExpectedPhoneRegions() {
  await nextTick();
  const formRef = props.formRef;
  const form =
    formRef && typeof formRef === "object" && "value" in formRef
      ? formRef.value
      : formRef;
  form?.validateField?.("expectedPhoneRegions");
}

function tabHasError(tab: string) {
  // Defensive: formRef may be undefined or not a ref
  const formRef = props.formRef;
  const form =
    formRef && typeof formRef === "object" && "value" in formRef
      ? formRef.value
      : undefined;
  if (!form || !form.fields) {
    return false;
  }
  const fields = tabFields[tab] || [];
  return form.fields.some(
    (f: any) => fields.includes(f.prop) && f.validateState === "error",
  );
}

function tabLabel(tab: string, label: string) {
  return tabHasError(tab)
    ? `${label} ` + '<span class="tab-error-dot"></span>'
    : label;
}

/**
 * Turning kiosk on also turns on online voting and, when the selection
 * process is empty, sets it to A (the list). Turning kiosk off does not
 * turn online voting off.
 */
const kioskEnabled = computed({
  get: () => electionSupportsKiosk(model.value.votingMethods),
  set: (enabled: boolean) => {
    if (enabled && (votingRestricted.value || !hostOffersOnlineVoting.value)) {
      return;
    }
    model.value.votingMethods = setElectionKioskEnabled(
      model.value.votingMethods,
      enabled,
    );
    // Kiosk login uses the same voter sign-in as online voting.
    if (enabled && hostOffersOnlineVoting.value && !votingRestricted.value) {
      model.value.useOnlineVoting = true;
      if (!model.value.onlineSelectionProcess) {
        model.value.onlineSelectionProcess = "A";
      }
    }
  },
});

function onUseOnlineVotingChange(enabled: string | number | boolean) {
  if (enabled && votingRestricted.value) {
    model.value.useOnlineVoting = false;
    return;
  }
  if (enabled && !model.value.onlineSelectionProcess) {
    model.value.onlineSelectionProcess = "A";
  }
}

const onlineSwitchDisabled = computed(
  () =>
    props.paidChannelBlockReason === "owner-restricted" ||
    (votingRestricted.value && model.value.useOnlineVoting !== true),
);

watch(
  () =>
    [
      hostOffersOnlineVoting.value,
      votingRestricted.value,
      model.value.useOnlineVoting,
      activeTab.value,
    ] as const,
  () => {
    const onlineHidden = !hostOffersOnlineVoting.value;
    const communicationHidden =
      onlineHidden ||
      votingRestricted.value ||
      model.value.useOnlineVoting !== true;
    if (onlineHidden && activeTab.value === "online-voting") {
      activeTab.value = "basic";
    }
    if (communicationHidden && activeTab.value === "communication") {
      activeTab.value = "basic";
    }
  },
);

/**
 * List mode is A, and a missing process is treated as A. B and C do not
 * warn. The warning stays off until the receiver count is a number and
 * Number to Elect is positive, and that count is smaller.
 */
const listModeBlocksOnlineSubmit = computed(() => {
  if (!model.value.useOnlineVoting) {
    return false;
  }
  const process = model.value.onlineSelectionProcess || "A";
  if (process === "B" || process === "C") {
    return false;
  }
  const eligible = props.eligibleReceiverCount;
  const needed = Number(model.value.numberToElect);
  if (typeof eligible !== "number" || !Number.isFinite(needed) || needed <= 0) {
    return false;
  }
  return eligible < needed;
});
</script>

<template>
  <el-tabs v-model="activeTab" class="electionFormTabs" type="border-card">
    <el-tab-pane
      :label="tabLabel('basic', $t('elections.tabs.basicInfo'))"
      name="basic"
    >
      <el-form-item :label="$t('elections.form.name')" prop="name">
        <el-input
          v-model="model.name"
          :placeholder="$t('elections.form.namePlaceholder')"
        />
      </el-form-item>

      <el-form-item :label="$t('elections.form.date')" prop="dateOfElection">
        <el-date-picker
          v-model="model.dateOfElection"
          type="date"
          :placeholder="$t('elections.form.datePlaceholder')"
          style="width: 100%"
        />
      </el-form-item>

      <el-form-item :label="$t('elections.form.convenor')" prop="convenor">
        <el-input
          v-model="model.convenor"
          :placeholder="$t('elections.form.convenorPlaceholder')"
        />
      </el-form-item>

      <el-form-item :label="$t('elections.form.type')" prop="electionType">
        <el-select
          v-model="model.electionType"
          :placeholder="$t('elections.form.typePlaceholder')"
          :disabled="hasBallotsEntered"
        >
          <el-option :label="$t('elections.electionTypes.LSA')" value="LSA" />
          <el-option :label="$t('elections.electionTypes.LSA1')" value="LSA1" />
          <el-option :label="$t('elections.electionTypes.LSA2')" value="LSA2" />
          <el-option :label="$t('elections.electionTypes.NSA')" value="NSA" />
          <el-option :label="$t('elections.electionTypes.Con')" value="Con" />
          <el-option :label="$t('elections.electionTypes.Reg')" value="Reg" />
          <el-option :label="$t('elections.electionTypes.Oth')" value="Oth" />
        </el-select>
        <span v-if="hasBallotsEntered" class="locked-hint">{{
          $t("elections.form.lockedByBallots")
        }}</span>
      </el-form-item>

      <el-form-item
        :label="$t('elections.form.electionMode')"
        prop="electionMode"
      >
        <el-select
          v-model="model.electionMode"
          :placeholder="$t('elections.form.modePlaceholder')"
          :disabled="hasBallotsEntered"
        >
          <el-option :label="$t('elections.electionModes.N')" value="N" />
          <el-option :label="$t('elections.electionModes.T')" value="T" />
          <el-option :label="$t('elections.electionModes.B')" value="B" />
        </el-select>
        <span v-if="hasBallotsEntered" class="locked-hint">{{
          $t("elections.form.lockedByBallots")
        }}</span>
      </el-form-item>

      <el-form-item :label="$t('elections.form.showAsTest')">
        <el-switch
          v-model="model.showAsTest"
          data-testid="election-show-as-test"
        />
      </el-form-item>
    </el-tab-pane>

    <el-tab-pane
      :label="tabLabel('rules', $t('elections.tabs.electionRules'))"
      name="rules"
    >
      <el-form-item
        :label="$t('elections.form.numberToElect')"
        prop="numberToElect"
      >
        <el-input-number
          v-model="model.numberToElect"
          :min="1"
          :max="50"
          :disabled="hasBallotsEntered"
        />
        <span v-if="hasBallotsEntered" class="locked-hint">{{
          $t("elections.form.lockedByBallots")
        }}</span>
      </el-form-item>

      <el-form-item
        :label="$t('elections.form.numberExtra')"
        prop="numberExtra"
      >
        <el-input-number v-model="model.numberExtra" :min="0" :max="20" />
      </el-form-item>
    </el-tab-pane>

    <el-tab-pane
      :label="tabLabel('voting-methods', $t('elections.tabs.votingMethods'))"
      name="voting-methods"
    >
      <p
        class="form-help always-on-methods"
        data-testid="paper-methods-always-on"
      >
        {{ $t("elections.form.paperMethodsAlwaysOn") }}
      </p>

      <el-form-item :label="$t('frontDesk.votingMethod.inPerson')">
        <el-switch
          :model-value="true"
          disabled
          data-testid="always-on-in-person"
        />
      </el-form-item>

      <el-form-item :label="$t('people.votingMethod.droppedOff')">
        <el-switch
          :model-value="true"
          disabled
          data-testid="always-on-dropped-off"
        />
      </el-form-item>

      <el-form-item :label="$t('frontDesk.votingMethod.mail')">
        <el-switch
          :model-value="true"
          disabled
          data-testid="always-on-mailed"
        />
      </el-form-item>

      <el-form-item :label="$t('elections.form.useCallInButton')">
        <el-switch v-model="model.useCallInButton" />
      </el-form-item>

      <el-form-item :label="$t('elections.form.useKiosk')">
        <el-switch
          v-model="kioskEnabled"
          data-testid="election-kiosk-toggle"
          :disabled="
            (votingRestricted || !hostOffersOnlineVoting) && !kioskEnabled
          "
        />
        <template #help>
          <span class="form-help">{{
            $t(
              hostOffersOnlineVoting
                ? "elections.form.useKioskHelp"
                : "elections.form.useKioskHelpInPerson",
            )
          }}</span>
        </template>
      </el-form-item>

      <el-form-item
        :label="$t('elections.form.customMethods')"
        prop="customMethods"
      >
        <el-input
          v-model="model.customMethods"
          :placeholder="$t('elections.form.customMethodsPlaceholder')"
        />
        <template #help>
          <span class="form-help">{{
            $t("elections.form.customMethodsHelp")
          }}</span>
        </template>
      </el-form-item>

      <el-form-item
        :label="$t('elections.form.votingMethods')"
        prop="votingMethods"
      >
        <el-input
          v-model="model.votingMethods"
          :placeholder="
            $t(
              hostOffersOnlineVoting
                ? 'elections.form.votingMethodsPlaceholder'
                : 'elections.form.votingMethodsPlaceholderInPerson',
            )
          "
        />
        <template #help>
          <span class="form-help">{{
            $t(
              hostOffersOnlineVoting
                ? "elections.form.votingMethodsHelp"
                : "elections.form.votingMethodsHelpInPerson",
            )
          }}</span>
        </template>
      </el-form-item>

      <el-form-item
        v-if="!hostOffersOnlineVoting"
        :label="$t('elections.form.expectedPhoneRegions')"
        prop="expectedPhoneRegions"
      >
        <el-input
          v-model="model.expectedPhoneRegions"
          maxlength="80"
          placeholder="CA, US"
          @input="validateExpectedPhoneRegions"
        />
        <template #help>
          <span class="form-help">{{
            $t("elections.form.expectedPhoneRegionsHelp")
          }}</span>
        </template>
      </el-form-item>
    </el-tab-pane>

    <el-tab-pane
      v-if="hostOffersOnlineVoting"
      :label="tabLabel('online-voting', $t('elections.tabs.onlineVoting'))"
      name="online-voting"
    >
      <el-alert
        v-if="votingRestricted"
        class="online-voting-restricted"
        data-testid="online-voting-restricted"
        type="info"
        :closable="false"
        show-icon
        :title="$t('elections.form.onlineVotingRestrictedNote')"
      />

      <el-alert
        v-if="listModeBlocksOnlineSubmit"
        class="online-list-shortfall"
        data-testid="online-list-shortfall"
        type="warning"
        :closable="false"
        show-icon
        :title="
          $t('elections.form.onlineListTooFewPeople', {
            eligible: eligibleReceiverCount ?? 0,
            count: model.numberToElect ?? 0,
          })
        "
      />

      <el-alert
        v-if="paidChannelKey"
        class="paid-channel-alert"
        type="warning"
        :closable="false"
        show-icon
        :title="
          $t(paidChannelKey, {
            used: paidSendsUsed ?? 0,
            allowance: paidSendAllowance ?? 0,
          })
        "
      />

      <el-form-item
        :label="$t('elections.form.expectedPhoneRegions')"
        prop="expectedPhoneRegions"
      >
        <el-input
          v-model="model.expectedPhoneRegions"
          maxlength="80"
          placeholder="CA, US"
          @input="validateExpectedPhoneRegions"
        />
        <template #help>
          <span class="form-help">{{
            $t("elections.form.expectedPhoneRegionsHelp")
          }}</span>
        </template>
      </el-form-item>

      <el-form-item :label="$t('elections.form.useOnlineVoting')">
        <el-switch
          v-model="model.useOnlineVoting"
          :disabled="onlineSwitchDisabled"
          @change="onUseOnlineVotingChange"
        />
        <template #help>
          <span class="form-help">{{
            $t("elections.form.useOnlineVotingHelp")
          }}</span>
        </template>
      </el-form-item>

      <el-form-item
        :label="$t('elections.form.onlineSelectionProcess')"
        prop="onlineSelectionProcess"
      >
        <el-radio-group
          v-model="model.onlineSelectionProcess"
          class="online-selection-process"
          :disabled="!model.useOnlineVoting"
        >
          <div class="process-option">
            <el-radio value="A">
              {{ $t("elections.form.onlineSelectionProcessList") }}
            </el-radio>
            <p class="form-help">
              {{ $t("elections.form.onlineSelectionProcessListHelp") }}
            </p>
          </div>
          <div class="process-option">
            <el-radio value="B">
              {{ $t("elections.form.onlineSelectionProcessRandom") }}
            </el-radio>
            <p class="form-help">
              {{ $t("elections.form.onlineSelectionProcessRandomHelp") }}
            </p>
          </div>
          <div class="process-option">
            <el-radio value="C">
              {{ $t("elections.form.onlineSelectionProcessBoth") }}
            </el-radio>
            <p class="form-help">
              {{ $t("elections.form.onlineSelectionProcessBothHelp") }}
            </p>
          </div>
        </el-radio-group>
      </el-form-item>
    </el-tab-pane>

    <el-tab-pane
      v-if="
        hostOffersOnlineVoting && model.useOnlineVoting && !votingRestricted
      "
      :label="tabLabel('communication', $t('elections.tabs.communication'))"
      name="communication"
    >
      <el-form-item
        :label="$t('elections.form.emailFromAddress')"
        prop="emailFromAddress"
      >
        <el-input
          v-model="model.emailFromAddress"
          :placeholder="$t('elections.form.emailFromAddressPlaceholder')"
        />
      </el-form-item>

      <el-form-item
        :label="$t('elections.form.emailFromName')"
        prop="emailFromName"
      >
        <el-input
          v-model="model.emailFromName"
          :placeholder="$t('elections.form.emailFromNamePlaceholder')"
        />
      </el-form-item>

      <el-form-item
        :label="$t('elections.form.emailSubject')"
        prop="emailSubject"
      >
        <el-input
          v-model="model.emailSubject"
          :placeholder="$t('elections.form.emailSubjectPlaceholder')"
        />
      </el-form-item>

      <el-form-item :label="$t('elections.form.emailText')" prop="emailText">
        <el-input
          v-model="model.emailText"
          type="textarea"
          :rows="6"
          :placeholder="$t('elections.form.emailTextPlaceholder')"
        />
      </el-form-item>

      <el-form-item :label="$t('elections.form.smsText')" prop="smsText">
        <el-input
          v-model="model.smsText"
          type="textarea"
          :rows="3"
          :placeholder="$t('elections.form.smsTextPlaceholder')"
        />
      </el-form-item>
    </el-tab-pane>

    <el-tab-pane
      :label="tabLabel('display-privacy', $t('elections.tabs.displayPrivacy'))"
      name="display-privacy"
    >
      <el-form-item :label="$t('elections.form.showFullReport')">
        <el-switch v-model="model.showFullReport" />
      </el-form-item>

      <el-form-item :label="$t('elections.form.hidePreBallotPages')">
        <el-switch v-model="model.hidePreBallotPages" />
      </el-form-item>

      <el-form-item :label="$t('elections.form.maskVotingMethod')">
        <el-switch v-model="model.maskVotingMethod" />
      </el-form-item>
    </el-tab-pane>

    <el-tab-pane
      :label="tabLabel('advanced', $t('elections.tabs.advanced'))"
      name="advanced"
    >
      <el-form-item
        :label="$t('elections.form.electionPasscode')"
        prop="electionPasscode"
      >
        <el-input
          v-model="model.electionPasscode"
          type="password"
          show-password
          :placeholder="$t('elections.form.electionPasscodePlaceholder')"
        />
        <template #help>
          <span class="form-help">{{
            $t("elections.form.electionPasscodeHelp")
          }}</span>
        </template>
      </el-form-item>

      <el-form-item :label="$t('elections.form.guestTellersCanAddPeople')">
        <el-switch
          v-model="model.guestTellersCanAddPeople"
          data-testid="guest-tellers-can-add-people"
        />
        <template #help>
          <span class="form-help">{{
            $t("elections.form.guestTellersCanAddPeopleHelp")
          }}</span>
        </template>
      </el-form-item>

      <el-form-item
        :label="$t('elections.form.linkedElection')"
        prop="linkedElectionGuid"
      >
        <span data-testid="linked-election-count">{{
          $t("elections.form.linkedElectionCount", {
            count: availableElections.length,
          })
        }}</span>
        <el-select
          v-model="model.linkedElectionGuid"
          :placeholder="$t('elections.form.linkedElectionPlaceholder')"
          clearable
          filterable
        >
          <el-option
            v-for="election in availableElections.filter((x) => x)"
            :key="election.electionGuid"
            :label="election.name"
            :value="election.electionGuid"
          />
        </el-select>
        <template #help>
          <span class="form-help">{{
            $t("elections.form.linkedElectionHelp")
          }}</span>
        </template>
      </el-form-item>

      <el-form-item
        :label="$t('elections.form.linkedElectionKind')"
        prop="linkedElectionKind"
      >
        <el-select
          v-model="model.linkedElectionKind"
          :placeholder="$t('elections.form.linkedElectionKindPlaceholder')"
        >
          <el-option label="Tie-break" value="TB" />
          <el-option label="Run-off" value="RO" />
        </el-select>
      </el-form-item>

      <el-form-item :label="$t('elections.form.flags')" prop="flags">
        <el-input
          v-model="model.flags"
          type="textarea"
          :rows="4"
          :placeholder="$t('elections.form.flagsPlaceholder')"
        />
        <template #help>
          <span class="form-help">{{ $t("elections.form.flagsHelp") }}</span>
        </template>
      </el-form-item>
    </el-tab-pane>
  </el-tabs>
</template>

<style lang="less">
.electionFormTabs {
  .form-help {
    font-size: 12px;
    color: #909399;
    display: block;
    margin-top: 4px;
  }

  .always-on-methods {
    margin: 0 0 12px;
  }

  .el-tabs__content {
    padding: 20px;
  }

  .tab-error-dot {
    display: inline-block;
    width: 8px;
    height: 8px;
    background: #f56c6c;
    border-radius: 50%;
    margin-left: 6px;
    vertical-align: middle;
  }

  .locked-hint {
    font-size: 12px;
    color: #909399;
    margin-left: 8px;
  }

  .online-selection-process {
    display: flex;
    flex-direction: column;
    align-items: stretch;
    gap: 12px;

    .process-option {
      display: flex;
      flex-direction: column;
      align-items: flex-start;
      gap: 4px;

      .el-radio {
        height: auto;
        align-items: flex-start;
        white-space: normal;
      }

      .form-help {
        margin: 0 0 0 22px;
      }
    }
  }
}
</style>
