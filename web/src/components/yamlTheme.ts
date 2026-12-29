import { HighlightStyle, syntaxHighlighting } from "@codemirror/language";
import { tags } from "@lezer/highlight";

export const yamlTheme = syntaxHighlighting(
  HighlightStyle.define([
    { tag: tags.propertyName, color: "#1e5792" },
    { tag: [tags.string, tags.labelName], color: "var(--accent)" },
    { tag: tags.number, color: "#925600" },
    {
      tag: [tags.bool, tags.null, tags.keyword, tags.typeName],
      color: "#7041a0",
    },
    { tag: [tags.comment, tags.punctuation], color: "var(--muted)" },
  ]),
);
