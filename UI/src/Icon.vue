<script setup lang="ts">
export type IconName =
  | 'folder' | 'refresh' | 'search' | 'close' | 'minimize' | 'maximize' | 'restore'
  | 'check' | 'minus' | 'to-top' | 'to-bottom' | 'arrow-right'
  | 'undo' | 'redo' | 'copy' | 'external' | 'trash' | 'shield' | 'warn' | 'grip' | 'play';

const props = withDefaults(defineProps<{ name: IconName; size?: number }>(), { size: 14 });
</script>

<template>
  <svg
    v-if="name === 'grip'"
    width="12"
    height="16"
    viewBox="0 0 12 16"
    fill="currentColor"
    aria-hidden="true"
  >
    <circle cx="3.5" cy="3.5" r="1.2" /><circle cx="8.5" cy="3.5" r="1.2" />
    <circle cx="3.5" cy="8" r="1.2" /><circle cx="8.5" cy="8" r="1.2" />
    <circle cx="3.5" cy="12.5" r="1.2" /><circle cx="8.5" cy="12.5" r="1.2" />
  </svg>

  <svg
    v-else
    :width="props.size"
    :height="props.size"
    :viewBox="name === 'minimize' || name === 'maximize' || name === 'restore' ? '0 0 10 10' : '0 0 16 16'"
    fill="none"
    stroke="currentColor"
    :stroke-width="name === 'minimize' || name === 'maximize' || name === 'restore' ? 1.15 : name === 'check' ? 2 : 1.5"
    stroke-linecap="round"
    stroke-linejoin="round"
    aria-hidden="true"
  >
    <path v-if="name === 'folder'" d="M1.5 4.2A1.2 1.2 0 0 1 2.7 3h3.4l1.4 1.6h5.8A1.2 1.2 0 0 1 14.5 5.8v6.5a1.2 1.2 0 0 1-1.2 1.2H2.7a1.2 1.2 0 0 1-1.2-1.2V4.2Z" />
    <path v-else-if="name === 'refresh'" d="M13.5 8a5.5 5.5 0 1 1-1.4-3.7M13.5 2.8v2.7h-2.7" />
    <template v-else-if="name === 'search'"><circle cx="7" cy="7" r="4.8" /><line x1="10.8" y1="10.8" x2="14.2" y2="14.2" /></template>
    <template v-else-if="name === 'close'"><line x1="3" y1="3" x2="13" y2="13" /><line x1="13" y1="3" x2="3" y2="13" /></template>
    <line v-else-if="name === 'minimize'" x1="1" y1="5" x2="9" y2="5" />
    <rect v-else-if="name === 'maximize'" x="1.5" y="1.5" width="7" height="7" />
    <template v-else-if="name === 'restore'"><rect x="1.5" y="3" width="5.5" height="5.5" /><path d="M3 3V1.5h5.5V7H7" /></template>
    <polyline v-else-if="name === 'check'" points="3 8.4 6.5 11.8 13.2 4.4" />
    <line v-else-if="name === 'minus'" x1="3.5" y1="8" x2="12.5" y2="8" />
    <template v-else-if="name === 'to-top'"><line x1="3" y1="3" x2="13" y2="3" /><path d="M8 13V5.6M4.8 8.5 8 5.3l3.2 3.2" /></template>
    <template v-else-if="name === 'to-bottom'"><line x1="3" y1="13" x2="13" y2="13" /><path d="M8 3v7.4M4.8 7.5 8 10.7l3.2-3.2" /></template>
    <path v-else-if="name === 'arrow-right'" d="M3 8h10M9 4l4 4-4 4" />
    <path v-else-if="name === 'undo'" d="M4.5 6.5H10a3.5 3.5 0 1 1 0 7H7.5M4.5 6.5l2.5-2.5M4.5 6.5L7 9" />
    <path v-else-if="name === 'redo'" d="M11.5 6.5H6a3.5 3.5 0 1 0 0 7h2.5M11.5 6.5L9 4M11.5 6.5L9 9" />
    <template v-else-if="name === 'copy'"><rect x="5.2" y="5.2" width="8.3" height="8.3" rx="1.4" /><path d="M10.8 5.2V3.6A1.3 1.3 0 0 0 9.5 2.3H3.6A1.3 1.3 0 0 0 2.3 3.6v5.9a1.3 1.3 0 0 0 1.3 1.3h1.6" /></template>
    <path v-else-if="name === 'external'" d="M9.5 2.5h4v4M13.5 2.5 7 9M12.5 9.2v3.1a1.2 1.2 0 0 1-1.2 1.2H3.7a1.2 1.2 0 0 1-1.2-1.2V4.7a1.2 1.2 0 0 1 1.2-1.2h3.1" />
    <path v-else-if="name === 'trash'" d="M2.5 4.2h11M6 4.2V2.8a.8.8 0 0 1 .8-.8h2.4a.8.8 0 0 1 .8.8v1.4M4 4.2l.7 8.8a1.2 1.2 0 0 0 1.2 1.1h4.2a1.2 1.2 0 0 0 1.2-1.1l.7-8.8" />
    <template v-else-if="name === 'shield'"><path d="M8 1.8 13.4 4v4.1c0 3.1-2.2 5.4-5.4 6.1-3.2-.7-5.4-3-5.4-6.1V4L8 1.8Z" /><path d="m5.8 8.1 1.5 1.5 3-3.1" /></template>
    <template v-else-if="name === 'warn'"><path d="M8 2.2 14.2 13H1.8L8 2.2Z" /><line x1="8" y1="6.2" x2="8" y2="9.4" /><circle cx="8" cy="11.4" r="0.7" fill="currentColor" stroke="none" /></template>
    <polygon v-else-if="name === 'play'" points="4.5 2.8 13.2 8 4.5 13.2" fill="currentColor" stroke="none" />
  </svg>
</template>
