<script lang="ts">
const weekdays = ["周日", "周一", "周二", "周三", "周四", "周五", "周六"];
const pad = (n: number) => String(n).padStart(2, "0");
const minutes = Array.from({ length: 60 }, (_, i) => ({
  value: String(i),
  label: pad(i) + " 分",
}));
const monthDays = Array.from({ length: 31 }, (_, i) => ({
  value: String(i + 1),
  label: i + 1 + " 日",
}));
monthDays.unshift({ value: "L", label: "最后一天" });
</script>

<script setup lang="ts">
import { computed } from "vue";
import { NButton, NTimePicker } from "naive-ui";
import AppSelect from "../../components/AppSelect.vue";
import ZoneSelect from "./ZoneSelect.vue";
import {
  intervals,
  readSchedule,
  writeSchedule,
  type Frequency,
  type Schedule,
} from "./schedule";
import type { Types } from "../../api/models";

const form = defineModel<Types["RemoteInput"]>({ required: true });
defineProps<{ batch?: boolean }>();
const plan = computed(() => readSchedule(form.value.cron));
const frequencies = computed(() => [
  { value: "manual", label: "仅手动" },
  { value: "interval", label: "按间隔" },
  { value: "daily", label: "每天" },
  { value: "weekly", label: "每周" },
  { value: "monthly", label: "每月" },
  ...(plan.value.frequency === "custom"
    ? [{ value: "custom", label: "保留原计划" }]
    : []),
]);
function toggleDay(day: number) {
  const days = new Set(plan.value.weekdays);
  if (!days.delete(day)) days.add(day);
  if (days.size) change({ weekdays: [...days] });
}
function change(fields: Partial<Schedule>) {
  form.value.cron = writeSchedule(
    { ...plan.value, ...fields },
    form.value.cron,
  );
}
function changeTime(value: string | null) {
  if (!value) return;
  const [hour, minute] = value.split(":").map(Number);
  change({ hour, minute });
}
</script>

<template>
  <AppSelect
    label="更新计划"
    :hide-label="batch"
    :model-value="batch && form.cron === undefined ? undefined : plan.frequency"
    :options="frequencies"
    @update:model-value="change({ frequency: $event as Frequency })"
  />
  <div v-if="plan.frequency !== 'manual'" class="schedule-fields">
    <template v-if="plan.frequency === 'interval'">
      <AppSelect
        label="更新间隔"
        :model-value="String(plan.interval)"
        :options="
          intervals.map((n) => ({
            value: String(n),
            label: n < 60 ? `每 ${n} 分钟` : `每 ${n / 60} 小时`,
          }))
        "
        @update:model-value="change({ interval: Number($event) })"
      />
      <AppSelect
        v-if="plan.interval >= 60"
        label="执行分钟"
        :model-value="String(plan.minute)"
        :options="minutes"
        @update:model-value="change({ minute: Number($event) })"
      />
    </template>
    <small v-else-if="plan.frequency === 'custom'" class="muted"
      >切换更新计划将替换原有的自定义计划。</small
    >
    <template v-else>
      <AppSelect
        v-if="plan.frequency === 'monthly'"
        label="每月日期"
        :model-value="plan.monthDay"
        :options="monthDays"
        @update:model-value="change({ monthDay: $event })"
      />
      <div class="select-field">
        <span>更新时间</span>
        <n-time-picker
          aria-label="更新时间"
          format="HH:mm"
          value-format="HH:mm"
          :clearable="false"
          :formatted-value="`${pad(plan.hour)}:${pad(plan.minute)}`"
          :actions="null"
          @update:formatted-value="changeTime"
        />
      </div>
    </template>
    <div v-if="!batch" class="select-field">
      <span>时区</span>
      <ZoneSelect v-model="form.zone" />
    </div>
  </div>
  <div
    v-if="plan.frequency === 'weekly'"
    class="days"
    role="group"
    aria-label="更新星期"
  >
    <n-button
      v-for="day in [1, 2, 3, 4, 5, 6, 0]"
      :key="day"
      :aria-pressed="plan.weekdays.includes(day)"
      :type="plan.weekdays.includes(day) ? 'primary' : 'default'"
      :secondary="plan.weekdays.includes(day)"
      @click="toggleDay(day)"
      >{{ weekdays[day] }}</n-button
    >
  </div>
  <small
    v-if="plan.frequency === 'monthly' && Number(plan.monthDay) > 28"
    class="muted month-tip"
    >没有该日期的月份将跳过更新。</small
  >
</template>

<style scoped>
.schedule-fields {
  grid-column: 1 / -1;
  display: grid;
  grid-template-columns: repeat(auto-fit, minmax(min(150px, 100%), 1fr));
  gap: 12px;
  align-items: center;
}
.days {
  display: grid;
  grid-template-columns: repeat(7, minmax(0, 1fr));
  gap: 6px;
}
.days .n-button {
  padding: 0;
}
.days,
.month-tip {
  grid-column: 1 / -1;
}
@container (max-width: 346px) {
  .days {
    grid-template-columns: repeat(4, minmax(0, 1fr));
  }
}
</style>
