<script setup lang="ts">
import { ref, defineAsyncComponent } from "vue";
import { NInput, NCollapse, NButton, type InputInst } from "naive-ui";
import type { Types } from "../../api/models";
import DisclosureItem from "../../components/DisclosureItem.vue";
import AppSelect from "../../components/AppSelect.vue";
import RemoteOptions from "./RemoteOptions.vue";
const YamlEditor = defineAsyncComponent(
  () => import("../../components/YamlEditor.vue"),
);
defineProps<{
  id: string;
  title: string;
  source: boolean;
  dirty: boolean;
  saving: boolean;
}>();
const form = defineModel<Types["RemoteInput"]>("form", { required: true });
const content = defineModel<string>("content", { required: true });
const simple = defineModel<string>("simple", { required: true });
const remote = defineModel<boolean>("remote", { required: true });
const emit = defineEmits<{ save: [again: boolean]; back: [] }>();
const nameInput = ref<InputInst>();
defineExpose({ focus: () => nameInput.value?.focus() });
</script>
<template>
  <form
    @submit.prevent="
      emit('save', ($event.submitter as HTMLButtonElement)?.value === 'again')
    "
  >
    <div v-if="!id" class="row spread">
      <h2>新建{{ title }}<small v-if="dirty">未保存</small></h2>
      <AppSelect
        label="来源类型"
        :disabled="saving"
        compact
        :model-value="remote ? '远程' : '本地'"
        :options="['本地', '远程']"
        @update:model-value="remote = $event === '远程'"
      />
    </div>
    <div class="row">
      <label
        >名称<n-input
          ref="nameInput"
          v-model:value.trim="form.name"
          :input-props="{ required: true }"
      /></label>
      <label v-if="source"
        >节点前缀<n-input v-model:value="form.prefix"
      /></label>
      <AppSelect
        v-else-if="!remote"
        v-model="simple"
        label="输入方式"
        :options="[
          { label: '原始条件', value: '' },
          'DOMAIN',
          'DOMAIN-SUFFIX',
          'DOMAIN-KEYWORD',
          'PROCESS-NAME',
          'IP-CIDR',
        ]"
      />
    </div>
    <template v-if="remote">
      <label
        >上游地址<n-input
          v-model:value.trim="form.url"
          placeholder="https://"
          :input-props="{
            required: true,
            type: 'url',
            pattern: '[Hh][Tt][Tt][Pp][Ss]://.+',
            title: '仅支持 HTTPS',
            autocomplete: 'off',
          }"
      /></label>
      <RemoteOptions v-model="form" :source="source" />
      <n-collapse
        ><DisclosureItem title="请求参数">
          <label
            >User-Agent<n-input
              v-model:value="form.userAgent"
              :placeholder="source ? '默认使用 Mihomo UA' : '选填'"
          /></label>
          <label
            >请求头<n-input
              v-model:value="form.headers"
              type="textarea"
              :rows="3"
              placeholder="每行一个 Header: value"
            />
          </label> </DisclosureItem
      ></n-collapse>
    </template>
    <YamlEditor v-else-if="source" v-model="content" label="节点 YAML" />
    <label v-else
      >{{ simple ? "每行一个值" : "匹配条件"
      }}<n-input
        v-model:value="content"
        type="textarea"
        :rows="5"
        :placeholder="simple ? 'example.org' : 'DOMAIN-SUFFIX,example.org'"
        :input-props="{ required: true }"
      />
    </label>

    <div v-if="!remote && !source && !simple" class="row">
      <n-button
        v-for="v in ['MATCH', 'GEOIP,CN']"
        :key="v"
        size="small"
        @click="form.name = content = v"
        >{{ v }}</n-button
      >
    </div>
    <footer class="resource-save">
      <n-button v-if="id" :disabled="!dirty" @click="emit('back')"
        >取消</n-button
      >
      <n-button v-else attr-type="submit" value="again" :disabled="saving"
        >保存并继续添加</n-button
      >
      <n-button type="primary" attr-type="submit" :loading="saving"
        >{{ id ? "保存" : "创建" }}{{ title }}</n-button
      >
    </footer>
  </form>
</template>
