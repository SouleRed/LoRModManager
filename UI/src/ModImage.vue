<script setup lang="ts">
import { onMounted, ref, watch } from 'vue';
import { loadCover } from './bridge';

const props = defineProps<{ id: string; available: boolean; detail?: boolean }>();
const src = ref<string>();

async function load() {
  const id = props.id;
  src.value = undefined;
  if (!props.available) return;
  const cover = await loadCover(id, !props.detail);
  if (props.id === id) src.value = cover ?? undefined;
}

onMounted(load);
watch(() => [props.id, props.available, props.detail], load);
</script>

<template>
  <div v-if="detail && src" class="archive-cover-stage">
    <img :src="src" alt="" draggable="false" @error="src = undefined">
  </div>
  <div v-else-if="!detail" class="row-cover-frame">
    <img v-if="src" :src="src" alt="" draggable="false" @error="src = undefined">
    <span v-else class="cover-placeholder-diamond" aria-hidden="true"></span>
  </div>
</template>
