<script setup lang="ts">
import { useApiErrorHandler } from "@/composables/useApiErrorHandler";
import { useNotifications } from "@/composables/useNotifications";
import { toApiEligibility } from "@/utils/eligibilityForm";
import {
  namePartsFromRaw,
  rawVoteReferenceName,
  type OnlineRawVote,
} from "@/utils/onlineVoteRaw";
import { computed, nextTick, ref, watch } from "vue";
import { useI18n } from "vue-i18n";
import { isGuestTeller } from "@/domain/guestTellerAccess";
import { useElectionStore } from "../../stores/electionStore";
import { usePeopleStore } from "../../stores/peopleStore";
import type { CreatePersonDto } from "../../types";
import type { SearchablePersonDto } from "../../types/Person";
import type { VoteDto } from "../../types/Vote";
import PersonForm from "../people/PersonForm.vue";

export type BallotVoteEntryType = "U01" | "U02" | "normal";

const props = defineProps<{
  electionGuid: string;
  ballotGuid: string;
  rawVote?: OnlineRawVote | null;
}>();

const emit = defineEmits<{
  "vote-drafted": [vote: VoteDto];
  cancel: [];
}>();

const peopleStore = usePeopleStore();
const electionStore = useElectionStore();
const { t } = useI18n();
const { showWarningMessage } = useNotifications();
const { handleApiError } = useApiErrorHandler();

function createdPersonLabel(person: {
  fullName?: string | null;
  firstName?: string | null;
  lastName?: string | null;
}): string {
  const fullName = person.fullName?.trim();
  if (fullName) {
    return fullName;
  }
  const lastName = person.lastName?.trim() ?? "";
  const firstName = person.firstName?.trim() ?? "";
  if (lastName && firstName) {
    return `${lastName}, ${firstName}`;
  }
  return lastName || firstName;
}

/** A guest teller can add a person only when the election flag is on. Everyone else can. */
const canAddNames = computed(() => {
  if (!isGuestTeller()) {
    return true;
  }
  return electionStore.currentElection?.guestTellersCanAddPeople === true;
});

const personFormRef = ref<InstanceType<typeof PersonForm>>();
/** U02 unreadable is the initial choice. U01 is unidentifiable. */
const voteEntryType = ref<BallotVoteEntryType>("U02");
const submitting = ref(false);

/** U01 and U02 store a spoiled vote with no person. "normal" creates a person. */
const isPersonLessVote = computed(
  () => voteEntryType.value === "U01" || voteEntryType.value === "U02",
);

const showPersonForm = computed(
  () => !isPersonLessVote.value && canAddNames.value,
);

const rawNameReference = computed(() =>
  props.rawVote ? rawVoteReferenceName(props.rawVote) : "",
);

watch(voteEntryType, async (type) => {
  if (type !== "normal" || !props.rawVote) {
    return;
  }
  await nextTick();
  const form = personFormRef.value?.form;
  if (!form) {
    return;
  }
  const parts = namePartsFromRaw(props.rawVote);
  form.firstName = parts.first;
  form.lastName = parts.last;
});

function getIneligibleReasonCode(): string | undefined {
  if (voteEntryType.value === "U01") {
    return "U01";
  }
  if (voteEntryType.value === "U02") {
    return "U02";
  }
  return undefined;
}

function buildPersonLessVote(): VoteDto {
  const reasonCode = getIneligibleReasonCode()!;
  return {
    rowId: 0,
    ballotGuid: props.ballotGuid,
    positionOnBallot: 0,
    statusCode: "Spoiled",
    ineligibleReasonCode: reasonCode,
  };
}

async function handleSubmit() {
  if (isPersonLessVote.value) {
    submitting.value = true;
    try {
      emit("vote-drafted", buildPersonLessVote());
    } finally {
      submitting.value = false;
    }
    return;
  }

  if (!canAddNames.value) {
    return;
  }

  const formComponent = personFormRef.value;
  if (!formComponent?.formRef) {
    return;
  }

  await formComponent.formRef.validate(async (valid) => {
    if (!valid) {
      return;
    }

    const form = formComponent.form;
    submitting.value = true;
    try {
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

      const person = await peopleStore.createPerson(dto);
      // U01 and U02 do not reach here. This is only a new Person record.
      showWarningMessage(
        t("ballots.personCreatedNotice", {
          name: createdPersonLabel(person),
        }),
      );
      const searchablePerson: SearchablePersonDto =
        peopleStore.enrichPersonForSearch(person);

      if (peopleStore.isCacheInitialized) {
        peopleStore.peopleCache.push(searchablePerson);
      }

      const isSpoiled = person.canReceiveVotes === false;
      const vote: VoteDto = {
        rowId: 0,
        ballotGuid: props.ballotGuid,
        positionOnBallot: 0,
        personGuid: person.personGuid,
        personFullName: person.fullName,
        statusCode: isSpoiled ? "Spoiled" : "ok",
        ineligibleReasonCode: isSpoiled
          ? (person.ineligibleReasonCode ??
            searchablePerson.ineligibleReasonCode)
          : undefined,
      };

      emit("vote-drafted", vote);
    } catch (error) {
      handleApiError(error);
    } finally {
      submitting.value = false;
    }
  });
}
</script>

<template>
  <div class="ballot-add-person-panel">
    <div v-if="rawNameReference" class="ballot-add-person-panel__raw-name">
      <div class="ballot-add-person-panel__raw-label">
        {{ $t("ballots.rawVoteNameReference") }}
      </div>
      <div class="ballot-add-person-panel__raw-value">
        {{ rawNameReference }}
      </div>
    </div>

    <el-form label-width="150px" label-position="left">
      <el-form-item :label="$t('ballots.voteEntryType')">
        <el-radio-group
          v-model="voteEntryType"
          class="ballot-add-person-panel__vote-entry-type"
        >
          <el-radio value="U02">
            {{ $t("ballots.voteEntryUnreadable") }}
          </el-radio>
          <el-radio value="U01">
            {{ $t("ballots.voteEntryUnidentifiable") }}
          </el-radio>
          <el-radio value="normal">
            {{ $t("ballots.voteEntryNameNotInTheList") }}
          </el-radio>
        </el-radio-group>
      </el-form-item>
    </el-form>

    <p v-if="isPersonLessVote" class="ballot-add-person-panel__hint">
      {{ $t("ballots.personLessVoteHint") }}
    </p>
    <p v-else-if="canAddNames" class="ballot-add-person-panel__hint">
      {{ $t("ballots.addNewNameIncludingSpoiled") }}
    </p>
    <p v-else class="ballot-add-person-panel__hint">
      {{ $t("ballots.askHeadTellerToAddName") }}
    </p>

    <PersonForm
      v-if="showPersonForm"
      ref="personFormRef"
      :election-guid="electionGuid"
      :is-edit="false"
      :show-delete="false"
      require-eligibility
      hide-actions
    />

    <div class="ballot-add-person-panel__actions">
      <el-button @click="$emit('cancel')">{{ $t("common.cancel") }}</el-button>
      <el-button
        type="primary"
        :loading="submitting"
        :disabled="!isPersonLessVote && !canAddNames"
        @click="handleSubmit"
      >
        {{ $t("common.save") }}
      </el-button>
    </div>
  </div>
</template>

<style lang="less">
.ballot-add-person-panel {
  .ballot-add-person-panel__raw-name {
    margin: 0 0 var(--spacing-4);
    text-align: center;
    padding: var(--spacing-3);
    background: var(--el-fill-color-light);
    border-radius: var(--el-border-radius-base);
  }

  .ballot-add-person-panel__raw-label {
    color: var(--el-text-color-secondary);
    font-size: var(--el-font-size-small);
    margin-bottom: 2px;
  }

  .ballot-add-person-panel__raw-value {
    font-weight: 600;
    font-size: var(--el-font-size-medium);
  }

  .ballot-add-person-panel__vote-entry-type {
    display: flex;
    flex-direction: column;
    align-items: flex-start;
  }

  .ballot-add-person-panel__hint {
    margin: 0 0 var(--spacing-4);
    color: var(--el-text-color-secondary);
    font-size: var(--el-font-size-small);
  }

  .ballot-add-person-panel__actions {
    display: flex;
    justify-content: flex-end;
    gap: var(--spacing-2);
    margin-top: var(--spacing-4);
    padding-top: var(--spacing-4);
    border-top: 1px solid var(--el-border-color-lighter);
  }
}
</style>
