<script setup lang="ts">
import { useApiErrorHandler } from "@/composables/useApiErrorHandler";
import { useNotifications } from "@/composables/useNotifications";
import { useOnlineVotingGate } from "@/composables/useOnlineVotingGate";
import type { RegistrationHistoryEntryDto } from "@/types/FrontDesk";
import { hasAcceptedBallot } from "@/utils/acceptedBallot";
import {
  ELIGIBLE_REASON_VALUE,
  isCannotVoteReasonDisabled,
  toApiEligibility,
  toFormEligibility,
} from "@/utils/eligibilityForm";
import {
  formatRegistrationHistoryDetails,
  formatRegistrationHistoryTime,
  parseRegistrationHistory,
  sortRegistrationHistoryNewestFirst,
} from "@/utils/formatRegistrationHistory";
import {
  phoneOnlineVoterAuthState,
  phoneOnlineVoterSmsState,
  phoneOnlineVoterWhatsAppState,
} from "@/utils/phoneOnlineVoterStatus";
import {
  electionSupportsKiosk,
  getVotingMethodLabel,
  isAcceptedOnlineBallotStatus,
  isPendingOnlineBallotStatus,
} from "@/utils/votingMethodLabels";
import { type FormInstance, type FormRules, ElMessageBox } from "element-plus";
import { computed, onMounted, reactive, ref, watch } from "vue";
import { useI18n } from "vue-i18n";
import { peopleService } from "../../services/peopleService";
import { useElectionStore } from "../../stores/electionStore";
import { useEligibilityStore } from "../../stores/eligibilityStore";
import { usePeopleStore } from "../../stores/peopleStore";
import type {
  CreatePersonDto,
  PersonDetailDto,
  PersonListDto,
  UpdatePersonDto,
} from "../../types";

const props = defineProps<{
  electionGuid: string;
  person?: PersonListDto | null;
  isEdit?: boolean;
  showDelete?: boolean;
  hideActions?: boolean;
  requireEligibility?: boolean;
}>();

const emit = defineEmits<{
  success: [];
  deleted: [];
  cancel: [];
}>();

const { t } = useI18n();

const peopleStore = usePeopleStore();
const electionStore = useElectionStore();
const eligibilityStore = useEligibilityStore();
const { showSuccessMessage } = useNotifications();
const { handleApiError } = useApiErrorHandler();

const formRef = ref<FormInstance>();
const submitting = ref(false);
const deleting = ref(false);
const loadingDetails = ref(false);
const personDetails = ref<PersonDetailDto | null>(null);

const form = reactive({
  firstName: "",
  lastName: "",
  otherNames: "",
  otherLastNames: "",
  otherInfo: "",
  email: "",
  phone: "",
  area: "",
  bahaiId: "",
  ineligibleReasonCode: props.requireEligibility ? "" : ELIGIBLE_REASON_VALUE,
});

/**
 * Shown when this person has a unit name, or any person in the loaded
 * list does. There is no election setting for it.
 */
const showUnitName = computed(() => {
  if (personDetails.value?.unitName?.trim()) {
    return true;
  }
  return peopleStore.peopleList.some((p) => Boolean(p.unitName?.trim()));
});

const onlineVotingGate = useOnlineVotingGate();
const showOnlineVoting = computed(
  () => !onlineVotingGate.hidesOnlineVoting(electionStore.currentElection),
);
const electionHasKiosk = computed(() =>
  electionSupportsKiosk(electionStore.currentElection?.votingMethods),
);
const kioskMintBlocked = computed(
  () =>
    electionStore.currentElection?.onlineVotingSuspended === true ||
    (onlineVotingGate.capabilitiesLoaded.value &&
      !onlineVotingGate.serverSupportsOnlineVoting.value),
);

const isEditMode = computed(() => props.isEdit === true);

/**
 * Edit only, and only when the election lists kiosk. Hidden once a
 * voting method is recorded, the kiosk code is consumed,
 * hasAcceptedBallot is true, or the online status is Processed.
 * Pending and Draft still show it.
 */
const showKioskCode = computed(
  () =>
    electionHasKiosk.value &&
    isEditMode.value &&
    personDetails.value !== null &&
    !personDetails.value.votingMethod &&
    !personDetails.value.kioskCodeConsumed &&
    !hasAcceptedBallot(personDetails.value) &&
    !isAcceptedOnlineBallotStatus(personDetails.value.onlineBallotStatus),
);

const generatingKioskCode = ref(false);
const settingSmsStatus = ref(false);
const checkingWhatsApp = ref(false);
const smsBlockReason = ref("");

const kioskExpiry = computed(() => {
  const raw = personDetails.value?.kioskCodeExpiresAt;
  if (!raw) {
    return null;
  }
  const expires = new Date(raw);
  if (Number.isNaN(expires.getTime())) {
    return null;
  }
  const minutesLeft = Math.max(
    0,
    Math.ceil((expires.getTime() - Date.now()) / 60_000),
  );
  return {
    expires,
    minutesLeft,
    expired: minutesLeft <= 0,
  };
});

const canDeletePerson = computed(() => personDetails.value?.canDelete === true);

/** A recorded voting method, or the detail flag for a processed online row. */
const personHasAcceptedBallot = computed(() =>
  hasAcceptedBallot(personDetails.value ?? {}),
);

const hasEligibilitySelection = computed(() =>
  Boolean(form.ineligibleReasonCode),
);

/**
 * No code yet means both rights are false. The eligible sentinel means
 * both are true. An unknown code also means both are false.
 */
const selectedEligibility = computed(() => {
  if (!form.ineligibleReasonCode) {
    return { canVote: false, canReceiveVotes: false };
  }
  if (form.ineligibleReasonCode === ELIGIBLE_REASON_VALUE) {
    return { canVote: true, canReceiveVotes: true };
  }

  const reason = eligibilityStore.getByCode(form.ineligibleReasonCode);
  return {
    canVote: reason?.canVote ?? false,
    canReceiveVotes: reason?.canReceiveVotes ?? false,
  };
});

const currentVotingMethodLabel = computed(() =>
  getVotingMethodLabel(personDetails.value?.votingMethod, t),
);

/**
 * Submitted and Processing are pending. Processed is accepted. Draft is
 * draft. Any other status, including empty, has no label.
 */
const onlineBallotStatusLabel = computed(() => {
  const status = personDetails.value?.onlineBallotStatus;
  if (isPendingOnlineBallotStatus(status)) {
    return t("people.onlineStatus.pending");
  }
  if (isAcceptedOnlineBallotStatus(status)) {
    return t("people.onlineStatus.accepted");
  }
  if (status === "Draft") {
    return t("people.onlineStatus.draft");
  }
  return null;
});

const registrationHistoryTitle = computed(() => {
  if (personDetails.value?.votingMethod) {
    return t("people.registrationHistoryWithMethod", {
      method: currentVotingMethodLabel.value,
    });
  }

  return t("people.registrationHistory");
});

const rules = computed<FormRules>(() => {
  const formRules: FormRules = {
    lastName: [
      {
        required: true,
        message: t("people.lastNameRequired"),
        trigger: "blur",
      },
    ],
    email: [
      { type: "email", message: t("people.emailInvalid"), trigger: "blur" },
    ],
  };

  if (props.requireEligibility) {
    formRules.ineligibleReasonCode = [
      {
        required: true,
        message: t("people.eligibilityRequired"),
        trigger: "change",
      },
    ];
  }

  return formRules;
});

const phoneOnlineVoter = computed(
  () => personDetails.value?.phoneOnlineVoter ?? null,
);

const phoneAuthText = computed(() => {
  const status = phoneOnlineVoter.value;
  if (!status) {
    return "";
  }
  const state = phoneOnlineVoterAuthState(status);
  if (state === "neverSeen") {
    return t("people.phoneOnlineVoter.neverSeen");
  }
  if (state === "notYetUsedForAuth") {
    return t("people.phoneOnlineVoter.notYetUsedForAuth");
  }
  return t("people.phoneOnlineVoter.firstRegistered", {
    time: formatRegistrationHistoryTime(status.whenRegistered),
  });
});

const phoneSmsText = computed(() => {
  const status = phoneOnlineVoter.value;
  if (!status) {
    return "";
  }
  const state = phoneOnlineVoterSmsState(status.smsStatus);
  if (state === "unchecked") {
    return t("people.phoneOnlineVoter.smsUnchecked");
  }
  if (state === "ok") {
    return t("people.phoneOnlineVoter.smsOk");
  }
  return t("people.phoneOnlineVoter.smsBlocked", {
    reason: status.smsStatus,
  });
});

const phoneSmsBlocked = computed(
  () =>
    phoneOnlineVoter.value !== null &&
    phoneOnlineVoterSmsState(phoneOnlineVoter.value.smsStatus) === "blocked",
);

const phoneWhatsAppText = computed(() => {
  const status = phoneOnlineVoter.value;
  if (!status) {
    return "";
  }
  const state = phoneOnlineVoterWhatsAppState(status.whatsAppStatus);
  if (state === "unchecked") {
    return t("people.phoneOnlineVoter.whatsAppUnchecked");
  }
  if (state === "ok") {
    return t("people.phoneOnlineVoter.whatsAppOk");
  }
  return t("people.phoneOnlineVoter.whatsAppReason", {
    reason: status.whatsAppStatus,
  });
});

const phoneWhatsAppNotOk = computed(
  () =>
    phoneOnlineVoter.value !== null &&
    phoneOnlineVoterWhatsAppState(phoneOnlineVoter.value.whatsAppStatus) ===
      "blocked",
);

const recentSmsLogs = computed(
  () => phoneOnlineVoter.value?.recentSmsLogs ?? [],
);

function smsLogStatusText(status: string | null | undefined): string {
  return status?.trim() || t("people.phoneOnlineVoter.smsLogNoStatus");
}

function smsLogTime(log: {
  sentDate: string | Date;
  lastDate?: string | Date | null;
}): string {
  return formatRegistrationHistoryTime(log.lastDate ?? log.sentDate);
}

const registrationHistory = computed((): RegistrationHistoryEntryDto[] => {
  if (!personDetails.value?.registrationHistory) {
    return [];
  }
  return sortRegistrationHistoryNewestFirst(
    parseRegistrationHistory(personDetails.value.registrationHistory),
  );
});

function formatHistoryDetails(entry: RegistrationHistoryEntryDto): string {
  return formatRegistrationHistoryDetails(entry, {
    t,
    getVotingMethodLabel: (method) => getVotingMethodLabel(method, t),
  });
}

onMounted(async () => {
  void onlineVotingGate.ensureLoaded();
  await Promise.all([
    eligibilityStore.fetchReasons(),
    electionStore.fetchElectionById(props.electionGuid),
  ]);
});

function resetForm() {
  form.firstName = "";
  form.lastName = "";
  form.otherNames = "";
  form.otherLastNames = "";
  form.otherInfo = "";
  form.email = "";
  form.phone = "";
  form.area = "";
  form.bahaiId = "";
  form.ineligibleReasonCode = props.requireEligibility
    ? ""
    : ELIGIBLE_REASON_VALUE;
  smsBlockReason.value = "";
}

watch(
  () => props.person,
  async (person) => {
    if (props.isEdit && person) {
      await loadPersonDetails();
    } else if (!props.isEdit) {
      resetForm();
      personDetails.value = null;
      smsBlockReason.value = "";
    }
  },
  { immediate: true },
);

async function applyPhoneSmsStatus(smsStatus: string) {
  if (!props.person) {
    return;
  }

  settingSmsStatus.value = true;
  try {
    await peopleService.setPhoneSmsStatus(props.person.personGuid, smsStatus);
    await loadPersonDetails();
    showSuccessMessage(t("people.phoneOnlineVoter.setSuccess"));
  } catch (error) {
    handleApiError(error);
  } finally {
    settingSmsStatus.value = false;
  }
}

async function handleSetSmsStatusOk() {
  await applyPhoneSmsStatus("OK");
}

async function handleSetSmsStatusBlocked() {
  const reason = smsBlockReason.value.trim();
  if (!reason) {
    return;
  }
  await applyPhoneSmsStatus(reason);
  smsBlockReason.value = "";
}

async function handleCheckWhatsApp() {
  if (!props.person) {
    return;
  }

  checkingWhatsApp.value = true;
  try {
    await peopleService.checkWhatsApp(props.person.personGuid);
    await loadPersonDetails();
    showSuccessMessage(t("people.phoneOnlineVoter.checkWhatsAppSuccess"));
  } catch (error) {
    handleApiError(error);
  } finally {
    checkingWhatsApp.value = false;
  }
}

async function handleGenerateKioskCode() {
  if (!props.person) {
    return;
  }

  generatingKioskCode.value = true;
  try {
    await peopleService.generateKioskCode(props.person.personGuid);
    await loadPersonDetails();
    showSuccessMessage(t("people.kioskCodeGenerated"));
  } catch (error) {
    handleApiError(error);
  } finally {
    generatingKioskCode.value = false;
  }
}

async function loadPersonDetails() {
  if (!props.person) {
    return;
  }

  loadingDetails.value = true;
  try {
    personDetails.value = await peopleService.getDetails(
      props.person.personGuid,
    );

    if (personDetails.value) {
      peopleStore.patchListPhoneOnlineVoter(
        props.person.personGuid,
        personDetails.value.phoneOnlineVoter ?? null,
      );
      form.firstName = personDetails.value.firstName || "";
      form.lastName = personDetails.value.lastName;
      form.otherNames = personDetails.value.otherNames || "";
      form.otherLastNames = personDetails.value.otherLastNames || "";
      form.otherInfo = personDetails.value.otherInfo || "";
      form.email = personDetails.value.email || "";
      form.phone = personDetails.value.phone || "";
      form.area = personDetails.value.area || "";
      form.bahaiId = personDetails.value.bahaiId || "";
      form.ineligibleReasonCode = toFormEligibility(
        personDetails.value.ineligibleReasonCode,
      );
    }
  } catch (error) {
    handleApiError(error);
  } finally {
    loadingDetails.value = false;
  }
}

async function handleSubmit() {
  if (!formRef.value) {
    return;
  }

  await formRef.value.validate(async (valid) => {
    if (valid) {
      submitting.value = true;
      try {
        if (props.isEdit && props.person) {
          const dto: UpdatePersonDto = {
            firstName: form.firstName || undefined,
            lastName: form.lastName,
            otherNames: form.otherNames || undefined,
            otherLastNames: form.otherLastNames || undefined,
            otherInfo: form.otherInfo || undefined,
            email: form.email || undefined,
            phone: form.phone || undefined,
            area: form.area || undefined,
            bahaiId: form.bahaiId || undefined,
            ineligibleReasonCode: toApiEligibility(form.ineligibleReasonCode),
          };
          await peopleStore.updatePerson(props.person.personGuid, dto);
          showSuccessMessage(t("people.updateSuccess"));
        } else {
          const dto: CreatePersonDto = {
            electionGuid: props.electionGuid,
            firstName: form.firstName || undefined,
            lastName: form.lastName,
            otherNames: form.otherNames || undefined,
            otherLastNames: form.otherLastNames || undefined,
            otherInfo: form.otherInfo || undefined,
            email: form.email || undefined,
            phone: form.phone || undefined,
            area: form.area || undefined,
            bahaiId: form.bahaiId || undefined,
            ineligibleReasonCode: toApiEligibility(form.ineligibleReasonCode),
          };
          await peopleStore.createPerson(dto);
          showSuccessMessage(t("people.createSuccess"));
        }
        emit("success");
      } catch (error) {
        handleApiError(error);
      } finally {
        submitting.value = false;
      }
    }
  });
}

async function handleDelete() {
  if (!props.person) {
    return;
  }

  try {
    await ElMessageBox.confirm(
      t("people.deleteConfirm", { name: props.person.fullName }),
      t("common.warning"),
      {
        confirmButtonText: t("common.delete"),
        cancelButtonText: t("common.cancel"),
        type: "warning",
      },
    );

    deleting.value = true;
    await peopleStore.deletePerson(props.person.personGuid);
    showSuccessMessage(t("people.deleteSuccess"));
    emit("deleted");
  } catch (error: unknown) {
    if (error !== "cancel") {
      handleApiError(error);
    }
  } finally {
    deleting.value = false;
  }
}

function swapNameFields() {
  const first = form.firstName;
  form.firstName = form.lastName;
  form.lastName = first;
}

function handleCancel() {
  formRef.value?.resetFields();
  personDetails.value = null;
  emit("cancel");
}

defineExpose({
  form,
  formRef,
  personDetails,
  handleSubmit,
  resetForm,
  loadPersonDetails,
});
</script>

<template>
  <div v-loading="loadingDetails" class="person-form">
    <el-form
      ref="formRef"
      :model="form"
      :rules="rules"
      label-width="150px"
      label-position="left"
    >
      <el-form-item :label="$t('people.firstName')" prop="firstName">
        <el-input v-model="form.firstName" />
      </el-form-item>

      <div class="person-form__name-swap">
        <el-button
          link
          size="small"
          class="person-form__swap-btn"
          @click="swapNameFields"
        >
          ↑ {{ $t("people.swapFirstLast") }} ↓
        </el-button>
      </div>

      <el-form-item :label="$t('people.lastName')" prop="lastName">
        <el-input v-model="form.lastName" />
      </el-form-item>

      <el-form-item :label="$t('people.bahaiId')" prop="bahaiId">
        <el-input v-model="form.bahaiId" />
      </el-form-item>

      <el-form-item
        :label="$t('eligibility.label')"
        prop="ineligibleReasonCode"
      >
        <div class="eligibility-field">
          <el-select
            v-model="form.ineligibleReasonCode"
            :placeholder="$t('eligibility.selectReason')"
            style="width: 100%"
          >
            <el-option-group :label="$t('eligibility.groupEligible')">
              <el-option
                :label="$t('eligibility.eligible')"
                :value="ELIGIBLE_REASON_VALUE"
              />
            </el-option-group>
            <el-option-group
              v-for="(reasons, group) in eligibilityStore.groupedReasons"
              :key="group"
              :label="$t(`eligibility.group${group}`)"
            >
              <el-option
                v-for="reason in reasons"
                :key="reason.code"
                :label="$t(`eligibility.${reason.code}`)"
                :value="reason.code"
                :disabled="
                  isCannotVoteReasonDisabled(reason, personHasAcceptedBallot)
                "
              />
            </el-option-group>
          </el-select>

          <p v-if="personHasAcceptedBallot" class="eligibility-locked-note">
            {{ $t("people.eligibilityLockedAfterVoted") }}
          </p>

          <div
            v-if="hasEligibilitySelection"
            class="eligibility-interpretation"
          >
            <div
              class="eligibility-interpretation-row"
              :class="{ 'is-no': !selectedEligibility.canVote }"
            >
              <span>{{ $t("people.canVoteInElection") }}</span>
              <span>{{
                selectedEligibility.canVote
                  ? $t("people.eligibilityYes")
                  : $t("people.eligibilityNo")
              }}</span>
            </div>
            <div
              class="eligibility-interpretation-row"
              :class="{ 'is-no': !selectedEligibility.canReceiveVotes }"
            >
              <span>{{ $t("people.canReceiveVotesInElection") }}</span>
              <span>{{
                selectedEligibility.canReceiveVotes
                  ? $t("people.eligibilityYes")
                  : $t("people.eligibilityNo")
              }}</span>
            </div>
          </div>
        </div>
      </el-form-item>

      <el-form-item :label="$t('people.otherNames')" prop="otherNames">
        <el-input v-model="form.otherNames" />
      </el-form-item>

      <el-form-item :label="$t('people.otherLastNames')" prop="otherLastNames">
        <el-input v-model="form.otherLastNames" />
      </el-form-item>

      <el-form-item :label="$t('people.otherInfo')" prop="otherInfo">
        <el-input v-model="form.otherInfo" />
      </el-form-item>

      <el-form-item :label="$t('people.area')" prop="area">
        <el-input v-model="form.area" />
      </el-form-item>

      <el-form-item :label="$t('people.email')" prop="email">
        <el-input v-model="form.email" type="email" />
      </el-form-item>

      <el-form-item :label="$t('people.phone')" prop="phone">
        <div class="phone-field">
          <el-input v-model="form.phone" />
          <div
            v-if="isEditMode && phoneOnlineVoter && showOnlineVoting"
            class="phone-online-voter"
          >
            <div class="phone-online-voter__row">
              <span>{{ $t("people.phoneOnlineVoter.auth") }}</span>
              <span>{{ phoneAuthText }}</span>
            </div>
            <div
              v-if="phoneOnlineVoter.whenLastLogin"
              class="phone-online-voter__row"
            >
              <span>{{ $t("people.phoneOnlineVoter.lastLogin") }}</span>
              <span>{{
                formatRegistrationHistoryTime(phoneOnlineVoter.whenLastLogin)
              }}</span>
            </div>
            <div
              class="phone-online-voter__row"
              :class="{ 'is-blocked': phoneSmsBlocked }"
            >
              <span>{{ $t("people.phoneOnlineVoter.smsStatus") }}</span>
              <span>{{ phoneSmsText }}</span>
            </div>
            <div
              class="phone-online-voter__row"
              :class="{ 'is-blocked': phoneWhatsAppNotOk }"
              data-testid="whatsapp-status-row"
            >
              <span>{{ $t("people.phoneOnlineVoter.whatsAppStatus") }}</span>
              <span>{{ phoneWhatsAppText }}</span>
            </div>
            <div class="phone-online-voter__set">
              <el-button
                data-testid="check-whatsapp"
                size="small"
                :loading="checkingWhatsApp"
                @click="handleCheckWhatsApp"
              >
                {{ $t("people.phoneOnlineVoter.checkWhatsApp") }}
              </el-button>
            </div>
            <div class="phone-online-voter__set">
              <el-button
                data-testid="set-sms-status-ok"
                size="small"
                :loading="settingSmsStatus"
                @click="handleSetSmsStatusOk"
              >
                {{ $t("people.phoneOnlineVoter.setOk") }}
              </el-button>
              <el-input
                v-model="smsBlockReason"
                data-testid="set-sms-status-reason"
                size="small"
                :placeholder="
                  $t('people.phoneOnlineVoter.blockReasonPlaceholder')
                "
                maxlength="50"
                @keyup.enter="handleSetSmsStatusBlocked"
              />
              <el-button
                data-testid="set-sms-status-block"
                size="small"
                :loading="settingSmsStatus"
                :disabled="!smsBlockReason.trim()"
                @click="handleSetSmsStatusBlocked"
              >
                {{ $t("people.phoneOnlineVoter.block") }}
              </el-button>
            </div>
            <p class="phone-online-voter__hint">
              {{ $t("people.phoneOnlineVoter.globalHint") }}
            </p>
            <div
              v-if="recentSmsLogs.length > 0"
              class="phone-online-voter__logs"
            >
              <div class="phone-online-voter__row">
                <span>{{ $t("people.phoneOnlineVoter.recentSms") }}</span>
              </div>
              <div
                v-for="(log, index) in recentSmsLogs"
                :key="index"
                class="phone-online-voter__log"
              >
                <span>{{ smsLogTime(log) }}</span>
                <span>
                  {{ smsLogStatusText(log.lastStatus) }}
                  <template v-if="log.errorCode != null">
                    ·
                    {{
                      $t("people.phoneOnlineVoter.smsLogError", {
                        code: log.errorCode,
                      })
                    }}
                  </template>
                </span>
              </div>
            </div>
          </div>
        </div>
      </el-form-item>

      <el-form-item v-if="showKioskCode" :label="$t('people.kioskCode')">
        <div class="kiosk-code-field">
          <el-input
            :model-value="personDetails?.kioskCode || ''"
            disabled
            :placeholder="$t('people.kioskCodeNone')"
          />
          <el-button
            class="kiosk-code-generate"
            data-testid="generate-kiosk-code"
            :loading="generatingKioskCode"
            :disabled="kioskMintBlocked"
            @click="handleGenerateKioskCode"
          >
            {{
              personDetails?.kioskCode
                ? $t("people.kioskCodeRenew")
                : $t("people.kioskCodeGenerate")
            }}
          </el-button>
          <p
            v-if="personDetails?.kioskCode && kioskExpiry?.expired"
            class="kiosk-code-note"
          >
            {{ $t("people.kioskCodeExpired") }}
          </p>
          <p
            v-else-if="personDetails?.kioskCode && kioskExpiry"
            class="kiosk-code-note"
          >
            {{
              $t("people.kioskCodeExpires", {
                time: kioskExpiry.expires.toLocaleTimeString(),
                minutes: kioskExpiry.minutesLeft,
              })
            }}
          </p>
          <p v-else class="kiosk-code-note">{{ $t("people.kioskCodeNote") }}</p>
        </div>
      </el-form-item>

      <el-form-item v-if="showUnitName" :label="$t('people.unitName')">
        <el-input :model-value="personDetails?.unitName || ''" disabled />
      </el-form-item>
    </el-form>
    <div v-if="!hideActions" class="person-form-actions">
      <el-button type="primary" :loading="submitting" @click="handleSubmit">
        {{ isEdit ? $t("common.save") : $t("common.create") }}
      </el-button>
      <el-button @click="handleCancel">{{ $t("common.cancel") }}</el-button>
    </div>
    <div v-if="isEditMode && personDetails" class="history-section">
      <el-divider />

      <div
        v-if="
          registrationHistory.length > 0 ||
          personDetails.votingMethod ||
          onlineBallotStatusLabel
        "
        class="registration-history"
      >
        <h4>{{ registrationHistoryTitle }}</h4>
        <p v-if="onlineBallotStatusLabel" class="online-ballot-status">
          {{ onlineBallotStatusLabel }}
        </p>
        <el-timeline v-if="registrationHistory.length > 0">
          <el-timeline-item
            v-for="(entry, index) in registrationHistory"
            :key="index"
            :timestamp="formatRegistrationHistoryTime(entry.timestamp)"
          >
            {{ formatHistoryDetails(entry) }}
          </el-timeline-item>
        </el-timeline>
      </div>
    </div>

    <div v-if="isEditMode && showDelete" class="person-form-delete">
      <el-button
        v-if="canDeletePerson"
        type="danger"
        :loading="deleting"
        @click="handleDelete"
      >
        {{ $t("common.delete") }}
      </el-button>
      <p v-else class="delete-not-allowed">
        {{ $t("people.deleteNotAllowed") }}
      </p>
    </div>
  </div>
</template>

<style lang="less">
.person-form {
  .person-form__name-swap {
    margin: calc(var(--spacing-1) * -6) 0 0 160px;
    opacity: 0.5;

    &:hover {
      opacity: 1;
    }
  }

  .person-form__swap-btn {
    padding: 0;
    height: auto;
    font-size: var(--el-font-size-extra-small);
    color: var(--el-text-color-secondary);
  }

  .history-section {
    margin-top: var(--spacing-4);

    h4 {
      margin: var(--spacing-3) 0 var(--spacing-2);
      font-size: var(--font-size-base);
      font-weight: var(--font-weight-semibold);
    }

    .registration-history,
    .vote-count {
      margin-bottom: var(--spacing-4);
    }

    .vote-count {
      padding: var(--spacing-2);
      background-color: var(--color-neutral-50);
      border-radius: var(--border-radius-sm);
    }
  }

  .person-form-actions {
    display: flex;
    justify-content: space-between;
    gap: var(--spacing-2);
    margin-top: var(--spacing-4);
    padding-top: var(--spacing-4);
    border-top: 1px solid var(--el-border-color-lighter);
  }

  .eligibility-field {
    width: 100%;
  }

  .eligibility-locked-note {
    margin: var(--spacing-1) 0 0;
    font-size: var(--font-size-sm);
    color: var(--color-neutral-500);
  }

  .eligibility-interpretation {
    margin-top: var(--spacing-2);
    display: grid;
    gap: var(--spacing-1);
    font-size: var(--font-size-sm);
    color: var(--color-neutral-600);
  }

  .eligibility-interpretation-row {
    display: flex;
    justify-content: space-between;
    gap: var(--spacing-3);
    padding: 0 var(--spacing-2);
    border-radius: var(--border-radius-sm);

    &.is-no {
      color: var(--el-color-danger);
      background-color: var(--el-color-danger-light-9);
    }
  }

  .phone-field {
    width: 100%;
  }

  .phone-online-voter {
    margin-top: var(--spacing-2);
    display: grid;
    gap: var(--spacing-1);
    font-size: var(--font-size-sm);
    color: var(--color-neutral-600);
  }

  .phone-online-voter__row {
    display: flex;
    justify-content: space-between;
    gap: var(--spacing-3);
    padding: 0 var(--spacing-2);
    border-radius: var(--border-radius-sm);

    &.is-blocked {
      color: var(--el-color-danger);
      background-color: var(--el-color-danger-light-9);
    }
  }

  .phone-online-voter__set {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: var(--spacing-2);
    padding: 0 var(--spacing-2);

    .el-input {
      flex: 1 1 12rem;
    }
  }

  .phone-online-voter__hint {
    margin: 0;
    padding: 0 var(--spacing-2);
    font-size: var(--font-size-sm);
    color: var(--color-neutral-500);
  }

  .phone-online-voter__logs {
    display: grid;
    gap: var(--spacing-1);
  }

  .phone-online-voter__log {
    display: flex;
    justify-content: space-between;
    gap: var(--spacing-3);
    padding: 0 var(--spacing-2);
    color: var(--color-neutral-500);
  }

  .kiosk-code-field {
    width: 100%;
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: var(--spacing-2);

    .el-input {
      flex: 1 1 12rem;
    }

    .kiosk-code-generate {
      flex: 0 0 auto;
    }

    .el-input.is-disabled,
    .el-input.is-disabled .el-input__wrapper,
    .el-input.is-disabled .el-input__inner {
      cursor: text;
    }
  }

  .kiosk-code-note,
  .online-ballot-status {
    margin: var(--spacing-1) 0 0;
    font-size: var(--font-size-sm);
    color: var(--color-neutral-500);
  }

  .kiosk-code-field .kiosk-code-note {
    flex: 1 1 100%;
  }

  .person-form-delete {
    margin-top: var(--spacing-6);
    padding-top: var(--spacing-4);
    border-top: 1px solid var(--el-border-color-lighter);
    text-align: right;
  }

  .delete-not-allowed {
    margin: 0;
    text-align: left;
    font-size: var(--font-size-sm);
    color: var(--color-neutral-500);
  }
}
</style>
