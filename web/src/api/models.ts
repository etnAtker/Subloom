import type { components } from "./api";
export type Types = components["schemas"];
export type Draft = Types["Draft"] & {
  currentBuildId?: string | null;
  error?: string;
  diagnostic?: { code: string; message: string };
  pending?: boolean;
  unpublishedChanges?: boolean;
  blocked?: boolean;
};
export type State = {
  id: string;
  source: boolean;
  owned: boolean;
  remote: boolean;
  enabled: boolean;
  detected?: string;
  settings?: Types["ResourceState"];
};
export type Agent = {
  id: string;
  name: string;
  enabled: boolean;
  online: boolean;
  latency?: number;
  version?: string;
};
export type Mirror = Types["MirrorInput"] & { id: string; count?: number };
