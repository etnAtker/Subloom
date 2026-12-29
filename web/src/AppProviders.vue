<script setup lang="ts">
import { computed, ref } from "vue";
import {
  NConfigProvider,
  NDialogProvider,
  NMessageProvider,
  zhCN,
  dateZhCN,
  type GlobalThemeOverrides,
} from "naive-ui";
import App from "./App.vue";
const locale = {
  ...zhCN,
  Input: { placeholder: "" },
  InputNumber: { placeholder: "" },
};
const mobile = matchMedia("(max-width: 767px)");
const small = ref(mobile.matches);
mobile.onchange = (e) => (small.value = e.matches);
const overrides = computed<GlobalThemeOverrides>(() => {
  const primary = "#08734b";
  const surface = "#ffffff";
  const height = small.value ? "44px" : "38px";
  return {
    common: {
      primaryColor: primary,
      primaryColorHover: "#096340",
      primaryColorPressed: "#064e37",
      primaryColorSuppl: primary,
      fontFamily: '"Fira Sans","Microsoft YaHei UI",sans-serif',
      borderRadius: "8px",
      heightMedium: height,
      heightLarge: height,
      heightSmall: small.value ? "44px" : "32px",
      borderColor: "#cad4df",
      textColorBase: "#17243a",
      textColor1: "#17243a",
      textColor2: "#27364d",
      textColor3: "#536176",
      successColor: primary,
      warningColor: "#925600",
      errorColor: "#ac2337",
      modalColor: surface,
      placeholderColor: "#69788b",
      popoverColor: surface,
      cardColor: surface,
      inputColor: surface,
    },
    Tabs: { tabGapMediumLine: small.value ? "12px" : "28px" },
    Drawer: { color: surface },
    Button: {
      heightMedium: small.value ? "44px" : "36px",
      textColorPrimary: "#fff",
      textColorHoverPrimary: "#fff",
      textColorPressedPrimary: "#fff",
    },
    Card: { borderRadius: "12px", colorModal: surface },
  };
});
</script>
<template>
  <n-config-provider
    :locale="locale"
    :date-locale="dateZhCN"
    :theme-overrides="overrides"
  >
    <n-dialog-provider
      ><n-message-provider :max="1"><App /></n-message-provider
    ></n-dialog-provider>
  </n-config-provider>
</template>
