<script setup lang="ts">
import { NCheckbox, NInput } from "naive-ui";
import { defaultInfoGroup } from "./profileSetup";
import AppSelect from "../../components/AppSelect.vue";
import type { Types } from "../../api/models";
const info = defineModel<Types["InfoOptions"]>({ required: true });
const fields = {
  used: "已用",
  total: "总量",
  remaining: "剩余",
  expire: "到期时间",
  days: "剩余天数",
};
function toggle() {
  info.value.group = info.value.group ? null : defaultInfoGroup();
}
</script>
<template>
  <section class="card">
    <h2>订阅信息</h2>
    <div class="row">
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
        <n-checkbox
          v-for="(label, k) in fields"
          :key="k"
          v-model:checked="info.group[k]"
          >{{ label }}</n-checkbox
        >
      </div>
    </template>
  </section>
</template>
