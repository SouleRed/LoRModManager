<script setup lang="ts">
import { computed, nextTick, ref, watch } from 'vue';
import { useVirtualizer } from '@tanstack/vue-virtual';
import type { Mod } from './bridge';
const props = defineProps<{ title: string; enabled: boolean; rows: Mod[]; selected: Set<string>;
  positions: Map<string, number>; locked: boolean; dragging: boolean; filtered: boolean }>();
const emit = defineEmits<{
  select: [id: string, event: MouseEvent]; toggle: [id: string]; drag: [id: string, event: DragEvent];
  end: []; move: [enabled: boolean, before?: string]; inspect: [id: string];
}>();
const list = ref<HTMLElement>();
const anchor = ref<number>();
let frame = 0;
let speed = 0;
let pointer = 0;
const rowHeight = 53;
const virtual = useVirtualizer(computed(() => ({
  count: props.rows.length, getScrollElement: () => list.value ?? null,
  estimateSize: () => rowHeight, overscan: 6, getItemKey: i => props.rows[i]?.id ?? i,
})));

function moveLine() {
  if (!list.value) return;
  const top = list.value.getBoundingClientRect().top;
  anchor.value = Math.max(0, Math.min(props.rows.length, Math.round((pointer - top + list.value.scrollTop) / rowHeight)));
}
function autoscroll() {
  if (!list.value || speed === 0) { frame = 0; return; }
  list.value.scrollTop += speed;
  moveLine();
  frame = requestAnimationFrame(autoscroll);
}
function hover(event: DragEvent) {
  if (!props.dragging || props.locked || props.filtered || !list.value) return;
  event.preventDefault();
  if (event.dataTransfer) event.dataTransfer.dropEffect = 'move';
  pointer = event.clientY;
  const rect = list.value.getBoundingClientRect();
  speed = pointer < rect.top + 38 ? -9 : pointer > rect.bottom - 38 ? 9 : 0;
  moveLine();
  if (speed && !frame) frame = requestAnimationFrame(autoscroll);
}
function leave(event?: DragEvent) {
  if (event && event.relatedTarget instanceof Node && list.value?.contains(event.relatedTarget)) return;
  anchor.value = undefined;
  speed = 0;
  cancelAnimationFrame(frame);
  frame = 0;
}
function drop(event: DragEvent) {
  if (anchor.value === undefined) return;
  event.preventDefault();
  const before = props.rows.slice(anchor.value).find(row => !props.selected.has(row.id))?.id;
  emit('move', props.enabled, before);
  leave();
}
watch(() => props.rows.map(row => row.id), async () => {
  if (!list.value || matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  const before = new Map(Array.from(list.value.querySelectorAll<HTMLElement>('[data-mod]'),
    row => [row.dataset.mod, row.getBoundingClientRect().top]));
  await nextTick();
  for (const row of list.value.querySelectorAll<HTMLElement>('[data-mod]')) {
    const old = before.get(row.dataset.mod);
    if (old === undefined) continue;
    const travel = old - row.getBoundingClientRect().top;
    if (travel === 0) continue;
    row.getAnimations().forEach(animation => animation.cancel());
    row.animate([{ transform: 'translateY(' + travel + 'px)' }, { transform: 'translateY(0)' }],
      { duration: 140, easing: 'cubic-bezier(.2,.8,.2,1)' });
  }
});
watch(() => props.dragging, active => { if (!active) leave(); });
defineExpose({ show(index: number) { virtual.value.scrollToIndex(index, {align:'center'}); } });
</script>

<template>
  <section class="pane">
    <header class="pane-head">
      <div><strong>{{ title }}</strong><span class="count">{{ rows.length }}</span></div>
      <small>{{ enabled ? '从上到下加载' : '拖入启用队列或双击启用' }}</small>
    </header>
    <div ref="list" class="scroll" :class="{target: anchor !== undefined}" role="listbox" aria-multiselectable="true"
      :aria-label="title" @dragover="hover" @dragleave="leave($event)" @drop="drop">
      <p v-if="!rows.length" class="empty">{{ filtered ? '没有符合筛选的 MOD' : enabled ? '启用队列为空' : '没有停用的 MOD' }}</p>
      <div class="virtual" :style="{height: virtual.getTotalSize() + 'px'}">
        <div v-for="item in virtual.getVirtualItems()" :key="String(item.key)" class="slot"
          :style="{ transform: 'translateY(' + item.start + 'px)', height: item.size + 'px' }">
          <div v-if="rows[item.index]" class="row" :data-mod="rows[item.index].id" :class="{ selected: selected.has(rows[item.index].id) }"
            role="option" :aria-selected="selected.has(rows[item.index].id)" tabindex="0"
            @click="emit('select', rows[item.index].id, $event)" @dblclick="emit('toggle', rows[item.index].id)"
            @keydown.enter.prevent="emit('toggle', rows[item.index].id)"
            @keydown.space.prevent="emit('select', rows[item.index].id, $event as unknown as MouseEvent)">
            <span class="position">{{ enabled ? String(positions.get(rows[item.index].id)).padStart(2, '0') : '–' }}</span>
            <span class="mod-name" :title="rows[item.index].id">{{ rows[item.index].title }}</span>
            <span v-if="rows[item.index].copies > 1 || !rows[item.index].paths.length" class="issue">
              {{ !rows[item.index].paths.length ? '缺失' : '重复' }}
            </span>
            <button class="source" :title="'查看 ' + rows[item.index].title"
              @click.stop="emit('inspect', rows[item.index].id)">{{ rows[item.index].sources[0] ?? '详情' }}</button>
            <span class="grip" :draggable="!locked && !filtered" title="拖动排序或跨栏"
              @dragstart="emit('drag', rows[item.index].id, $event)" @dragend="emit('end')">⠿</span>
          </div>
        </div>
        <div v-if="anchor !== undefined" class="insert" :style="{top: anchor * rowHeight + 'px'}"></div>
      </div>
    </div>
  </section>
</template>
