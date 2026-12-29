import { createApp } from "vue";
import { createPinia } from "pinia";
import AppProviders from "./AppProviders.vue";
import "./style.css";
createApp(AppProviders).use(createPinia()).mount("#app");
