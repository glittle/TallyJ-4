<template>
  <div class="create-election-page">
    <el-card>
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
          :form-ref="formRef"
          force-basic-tab
          :host-supports-online-voting="hostSupportsOnlineVoting"
          :online-voting-suspended="ownerBlocksOnlineVoting"
        />

        <el-form-item style="margin-top: 20px">
          <el-button type="primary" :loading="submitting" @click="submitForm">
            {{ $t("common.create") }}
          </el-button>
          <el-button @click="cancel">
            {{ $t("common.cancel") }}
          </el-button>
        </el-form-item>
      </el-form>
    </el-card>
  </div>
</template>

<script setup lang="ts">
import { computed, ref, reactive, onMounted } from "vue";
import { authService } from "@/services/authService";
import { useOnlineVotingGate } from "@/composables/useOnlineVotingGate";
import { useRouter } from "vue-router";
import { useI18n } from "vue-i18n";
import { type FormInstance, type FormRules } from "element-plus";
import { useNotifications } from "@/composables/useNotifications";
import { useApiErrorHandler } from "@/composables/useApiErrorHandler";
import { useElectionStore } from "../../stores/electionStore";
import type { CreateElectionDto, LinkedElectionOption } from "../../types";
import {
  applyServerFieldErrors,
  mapServerValidationErrors,
} from "@/utils/formServerErrors";
import ElectionFormTabs from "../../components/elections/ElectionFormTabs.vue";
import { tellerPasscodeLengthError } from "@/domain/tellerPasscode";
import { expectedPhoneRegionsRule } from "@/utils/expectedPhoneRegions";

const router = useRouter();
const { t } = useI18n();
const electionStore = useElectionStore();
const { showSuccessMessage } = useNotifications();
const { handleApiError } = useApiErrorHandler();

const formRef = ref<FormInstance>();
const submitting = ref(false);
const ownerBlocksOnlineVoting = ref(false);
const { capabilitiesLoaded, serverSupportsOnlineVoting, ensureLoaded } =
  useOnlineVotingGate();
const hostSupportsOnlineVoting = computed(
  () => !capabilitiesLoaded.value || serverSupportsOnlineVoting.value,
);
const availableElections = ref<LinkedElectionOption[]>([]);

// `let` is required here so the Vue compiler does not emit
// "`v-model` cannot update a `const` reactive binding" for <ElectionFormTabs v-model="form">
// eslint-disable-next-line prefer-const
let form = reactive<CreateElectionDto>({
  name: "",
  dateOfElection: undefined,
  electionType: "LSA",
  numberToElect: 9,
  convenor: "",
  electionMode: "N",
  numberExtra: 0,
  showFullReport: true,
  listForPublic: false,
  showAsTest: false,
  guestTellersCanAddPeople: false,
  useOnlineVoting: false,
  onlineSelectionProcess: "A",
  expectedPhoneRegions: "",
});

const rules = reactive<FormRules>({
  name: [
    {
      required: true,
      message: t("elections.form.nameRequired"),
      trigger: ["blur", "input"],
    },
  ],
  dateOfElection: [
    {
      required: true,
      message: t("elections.form.dateRequired"),
      trigger: "change",
    },
  ],
  electionType: [
    {
      required: true,
      message: t("elections.form.typeRequired"),
      trigger: "change",
    },
  ],
  numberToElect: [
    {
      required: true,
      message: t("elections.form.numberToElectRequired"),
      trigger: "blur",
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
        if (tellerPasscodeLengthError(value) === "too-short") {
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
    const restriction = await authService.getOwnerRestriction();
    ownerBlocksOnlineVoting.value =
      restriction.blocksSends === true || restriction.sendsFrozen === true;
  } catch {
    ownerBlocksOnlineVoting.value = false;
  }
  try {
    await electionStore.fetchElections();
    availableElections.value = electionStore.elections || [];
  } catch (error) {
    console.error(
      "Failed to fetch elections for linked election dropdown",
      error,
    );
  }
});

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
    const dto: CreateElectionDto = {
      ...form,
      dateOfElection: form.dateOfElection
        ? new Date(form.dateOfElection).toISOString()
        : undefined,
    };

    const election = await electionStore.createElection(dto);
    showSuccessMessage(t("elections.createSuccess"));
    router.push(`/elections/${election.electionGuid}`);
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
  router.back();
}
</script>

<style lang="less">
.create-election-page {
  max-width: 800px;
  margin: 0 auto;

  .card-header h2 {
    margin: 0;
    font-size: 20px;
    color: #303133;
  }
}
</style>
