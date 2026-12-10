<script setup lang="ts">
import { useTurnstile } from "@/composables/useTurnstile";
import { nextTick, onMounted } from "vue";

const props = defineProps<{
  action: string;
}>();

const {
  enabled,
  failed,
  host,
  load,
  loadError,
  renderWidget,
  reset,
  tokenForSubmit,
  whenAutoJoin,
} = useTurnstile(props.action);

function setHost(el: unknown) {
  host.value = el instanceof HTMLElement ? el : null;
}

onMounted(async () => {
  await load();
  if (!enabled.value) {
    return;
  }
  await nextTick();
  try {
    await renderWidget();
  } catch {
    failed.value = true;
  }
});

defineExpose({ reset, tokenForSubmit, whenAutoJoin });
</script>

<template>
  <p
    v-if="loadError"
    class="turnstile-widget turnstile-widget-note"
    role="status"
    data-testid="turnstile-reload"
  >
    {{ $t("auth.errors.turnstileReload") }}
  </p>
  <div
    v-else-if="enabled"
    class="turnstile-widget"
    data-testid="turnstile-widget"
  >
    <div :ref="setHost" class="turnstile-widget-host"></div>
    <p v-if="failed" class="turnstile-widget-note" role="status">
      {{ $t("auth.errors.turnstileNotReady") }}
    </p>
  </div>
</template>

<style lang="less">
.turnstile-widget {
  margin: 0 0 12px;
}

.turnstile-widget-note {
  margin: 8px 0 0;
  color: var(--el-color-danger);
}
</style>
