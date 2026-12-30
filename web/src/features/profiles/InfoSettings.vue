<script setup lang="ts">
import { NCheckbox, NInput, NInputNumber } from "naive-ui";
import { defaultInfoGroup } from "./profileSetup";
import AppSelect from "../../components/AppSelect.vue";
import type { Types } from "../../api/models";
const info = defineModel<Types["InfoOptions"]>({ required: true });
function toggle() {
  info.value.group = info.value.group ? null : defaultInfoGroup();
}
</script>
<template>
  <section class="card">
    <h2>订阅信息</h2>
    <div class="row">
      <label
        >客户端更新间隔（小时）
        <n-input-number
          :value="
            info.updateIntervalHours == null
              ? null
              : Number(info.updateIntervalHours)
          "
          :min="1"
          :precision="0"
          clearable
          placeholder="由客户端决定"
          @update:value="info.updateIntervalHours = $event"
        />
      </label>
      <n-checkbox v-model:checked="info.generateUserInfoHeader"
        >合并流量响应头</n-checkbox
      >
      <n-checkbox :checked="!!info.group" @update:checked="toggle"
        >显示信息组</n-checkbox
      >
    </div>
    <template v-if="info.group">
      <div class="row">
        <label>组名<n-input v-model:value="info.group.name" /></label>
        <AppSelect
          v-model="info.group.mode"
          label="展示范围"
          :options="[
            { value: 'total', label: '汇总' },
            { value: 'source', label: '按来源' },
            { value: 'both', label: '汇总与来源' },
          ]"
        />
      </div>
      <div class="row">
        <n-checkbox v-model:checked="info.group.used">流量</n-checkbox>
        <n-checkbox v-model:checked="info.group.expire">到期日期</n-checkbox>
      </div>
    </template>
  </section>
</template>
