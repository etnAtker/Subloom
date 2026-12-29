<script setup lang="ts">
import { ref, nextTick, onMounted, onBeforeUnmount, watch } from "vue";
import { basicSetup } from "codemirror";
import { EditorView, keymap } from "@codemirror/view";
import {
  indentWithTab,
  indentMore,
  indentLess,
  isolateHistory,
} from "@codemirror/commands";
import { indentUnit } from "@codemirror/language";
import { linter, setDiagnostics, type Diagnostic } from "@codemirror/lint";
import { yaml } from "@codemirror/lang-yaml";
import { yamlTheme } from "./yamlTheme";
import { NButton } from "naive-ui";
import {
  IndentDecrease,
  IndentIncrease,
  Maximize2,
  Minimize2,
  CircleAlert,
} from "lucide-vue-next";
import { readYaml } from "./yamlDocument";

const model = defineModel<string>({ required: true });
const props = defineProps<{ label: string }>();
const el = ref<HTMLElement>();
const dialog = ref<HTMLDialogElement>();
const expanded = ref(false);
const problem = ref<{ from: number; text: string }>();
let view: EditorView;

function report(first?: Diagnostic) {
  if (!first) {
    problem.value = undefined;
    return;
  }
  const line = view.state.doc.lineAt(first.from);
  problem.value = {
    from: first.from,
    text: `第 ${line.number} 行，第 ${first.from - line.from + 1} 列 · ${first.message}`,
  };
}

function locateProblem() {
  if (problem.value) {
    view.dispatch({
      selection: { anchor: problem.value.from },
      scrollIntoView: true,
    });
    view.focus();
  }
}

function format() {
  const text = view.state.doc.toString();
  const yamlDoc = readYaml(text);
  if (yamlDoc.diagnostics.length) {
    view.dispatch(setDiagnostics(view.state, yamlDoc.diagnostics));
    report(yamlDoc.diagnostics[0]);
    locateProblem();
    return true;
  }
  const next = yamlDoc.format();
  if (next !== text) {
    const current = view.state.doc.lineAt(view.state.selection.main.head);
    const formatted = view.state.toText(next);
    const line = formatted.line(Math.min(current.number, formatted.lines));
    view.dispatch({
      changes: { from: 0, to: text.length, insert: formatted },
      selection: {
        anchor: Math.min(
          line.to,
          line.from + view.state.selection.main.head - current.from,
        ),
      },
      annotations: isolateHistory.of("full"),
      scrollIntoView: true,
    });
  }
  view.focus();
  return true;
}

function indent(command: typeof indentMore) {
  command(view);
  view.focus();
}

async function toggleFullscreen() {
  expanded.value = !expanded.value;
  if (!expanded.value) dialog.value!.close();
  await nextTick();
  if (expanded.value) dialog.value!.showModal();
  view.requestMeasure();
  view.focus();
}

onMounted(() => {
  view = new EditorView({
    parent: el.value,
    doc: model.value,
    extensions: [
      keymap.of([indentWithTab, { key: "Shift-Alt-f", run: format }]),
      basicSetup,
      yaml(),
      indentUnit.of("  "),
      yamlTheme,
      linter(
        (editor) => {
          const { diagnostics } = readYaml(editor.state.doc.toString());
          report(diagnostics[0]);
          return diagnostics;
        },
        { delay: 350 },
      ),
      EditorView.lineWrapping,
      EditorView.contentAttributes.of({ "aria-label": props.label }),
      EditorView.updateListener.of((u) => {
        if (u.docChanged) {
          problem.value = undefined;
          model.value = u.state.doc.toString();
        }
      }),
    ],
  });
});
watch(model, (v) => {
  if (view.state.doc.toString() !== v)
    view.dispatch({
      changes: { from: 0, to: view.state.doc.length, insert: v },
    });
});
onBeforeUnmount(() => view.destroy());
</script>
<template>
  <dialog
    ref="dialog"
    class="yaml-fullscreen"
    :aria-label="label + ' · 全屏'"
    @cancel.prevent="toggleFullscreen"
  />
  <Teleport :to="dialog ?? 'body'" :disabled="!expanded">
    <div class="editor">
      <div class="editor-bar">
        <span>{{ label }}</span>
        <n-button
          quaternary
          class="icon-action"
          title="减少缩进 (Shift+Tab)"
          aria-label="减少缩进"
          @click="indent(indentLess)"
          ><IndentDecrease
        /></n-button>
        <n-button
          quaternary
          class="icon-action"
          title="增加缩进 (Tab)"
          aria-label="增加缩进"
          @click="indent(indentMore)"
          ><IndentIncrease
        /></n-button>
        <n-button
          quaternary
          size="small"
          title="格式化 (Shift+Alt+F)"
          @click="format"
          >格式化</n-button
        >
        <n-button
          quaternary
          class="icon-action"
          :aria-label="expanded ? '退出全屏' : '全屏编辑'"
          :title="expanded ? '退出全屏 (Esc)' : '全屏编辑'"
          @click="toggleFullscreen"
        >
          <Minimize2 v-if="expanded" /><Maximize2 v-else />
        </n-button>
      </div>
      <div ref="el" class="editor-body" />
      <button
        v-if="problem"
        type="button"
        class="editor-problem"
        aria-live="polite"
        @click="locateProblem"
      >
        <CircleAlert />{{ problem.text }}
      </button>
    </div>
  </Teleport>
</template>
<style scoped>
.editor-bar,
.editor-problem {
  display: flex;
  align-items: center;
}
.editor-bar {
  flex-wrap: wrap;
}
.editor-bar > span {
  margin-right: auto;
}
.editor-bar .n-button {
  min-height: var(--control);
}
@media (max-width: 359px) {
  .editor-bar > span {
    font-size: 13px;
  }
  .editor-bar .n-button:not(.icon-action) {
    padding-inline: 4px;
  }
}
.editor-body {
  overflow: hidden;
  resize: vertical;
  height: var(--editor-height, 230px);
  min-height: 120px;
  border: 1px solid var(--line);
  border-radius: 8px;
}
.editor-body:focus-within {
  border-color: var(--accent);
  box-shadow: 0 0 0 2px color-mix(in srgb, var(--accent) 15%, transparent);
}
.editor-body :deep(.cm-editor) {
  height: 100%;
  font:
    14px/1.65 "Fira Code",
    Consolas,
    monospace;
  color: var(--ink);
  background: var(--surface);
  outline: none;
}
.editor-body :deep(.cm-scroller) {
  font-family: inherit;
  line-height: inherit;
  overflow: auto;
}
.editor-body :deep(.cm-gutters) {
  background: var(--bg);
  color: var(--muted);
  border-color: var(--line);
}
.editor-body :deep(.cm-activeLine),
.editor-body :deep(.cm-activeLineGutter) {
  background: color-mix(in srgb, var(--accent) 8%, transparent);
}
.editor-body :deep(.cm-focused .cm-selectionLayer .cm-selectionBackground) {
  background: #cde8dc;
}
.editor-problem {
  justify-self: start;
  gap: 6px;
  text-align: left;
  font: inherit;
  font-size: 13px;
  font-weight: 400;
  color: var(--danger);
  background: none;
  border: 0;
  padding: 4px 0;
  cursor: pointer;
}
.editor-problem svg {
  flex: none;
}
.yaml-fullscreen {
  width: 100%;
  height: 100dvh;
  max-width: none;
  max-height: none;
  padding: var(--gutter);
  border: 0;
  background: var(--surface);
  color: var(--ink);
  font: inherit;
}
.yaml-fullscreen .editor {
  height: 100%;
  grid-template-rows: auto minmax(0, 1fr) auto;
}
.yaml-fullscreen .editor-body {
  height: 100% !important;
  min-height: 0;
  resize: none;
}
:global(html:has(.yaml-fullscreen[open])) {
  overflow: hidden;
}
</style>
