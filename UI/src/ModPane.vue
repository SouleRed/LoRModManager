<script setup lang="ts">
import { computed, nextTick, onBeforeUnmount, ref, watch } from 'vue';
import { useVirtualizer } from '@tanstack/vue-virtual';
import type { Mod } from './bridge';
import ModImage from './ModImage.vue';
import Icon from './Icon.vue';

const props = defineProps<{
  rows: Mod[];
  selected: Set<string>;
  enabled: Set<string>;
  positions: Map<string, number>;
  locked: boolean;
  filtered: boolean;
}>();
const emit = defineEmits<{
  select: [id: string, event: MouseEvent];
  toggle: [id: string];
  move: [before?: string];
}>();

const list = ref<HTMLElement>();
const rowHeight = 58;

type DragState = {
  x: number;
  y: number;
  width: number;
  mod: Mod;
  count: number;
  ids: Set<string>;
  slotIndex: number;
  initialSlotIndex: number;
};

const drag = ref<DragState>();
let frame = 0;
let suppressFlip = false;
let origin: {
  pointer: number;
  x: number;
  y: number;
  left: number;
  top: number;
  width: number;
  mod: Mod;
} | undefined;
let cursor = { x: 0, y: 0 };

const stationaryRows = computed(() => {
  if (!drag.value) return props.rows;
  const ids = drag.value.ids;
  return props.rows.filter(row => !ids.has(row.id));
});

const trackHeight = computed(() =>
  (drag.value ? stationaryRows.value.length + 1 : props.rows.length) * rowHeight,
);

const virtual = useVirtualizer(computed(() => ({
  count: stationaryRows.value.length,
  getScrollElement: () => list.value ?? null,
  estimateSize: () => rowHeight,
  overscan: 8,
  getItemKey: i => stationaryRows.value[i]?.id ?? i,
})));

function visualTop(index: number, start: number): number {
  if (!drag.value) return start;
  return (index >= drag.value.slotIndex ? index + 1 : index) * rowHeight;
}

function visualPosition(row: Mod, index: number): number {
  if (!drag.value) return props.positions.get(row.id) ?? index + 1;
  return index >= drag.value.slotIndex ? index + 1 + drag.value.count : index + 1;
}

function begin(event: PointerEvent, mod: Mod) {
  if (props.filtered || props.locked || event.button !== 0) return;
  const rowEl = (event.currentTarget as HTMLElement).closest('.mod-row');
  if (!rowEl) return;
  const row = rowEl.getBoundingClientRect();
  if (!props.selected.has(mod.id)) emit('select', mod.id, event);
  origin = {
    pointer: event.pointerId,
    x: event.clientX,
    y: event.clientY,
    left: row.left,
    top: row.top,
    width: row.width,
    mod,
  };
  cursor = { x: event.clientX, y: event.clientY };
  list.value?.setPointerCapture(event.pointerId);
}

function update() {
  if (!list.value || !origin || !drag.value) return;
  const bounds = list.value.getBoundingClientRect();

  // Gentle horizontal damping so the floating slot stays aligned with the column
  const dx = cursor.x - origin.x;
  const dampedDx = Math.sign(dx) * Math.min(Math.abs(dx) * 0.25, 14);
  drag.value.x = origin.left + dampedDx;

  // Clamp vertical position gently near the list viewport
  const rawY = origin.top + (cursor.y - origin.y);
  drag.value.y = Math.max(bounds.top - 12, Math.min(bounds.bottom - rowHeight + 18, rawY));

  // Smooth edge auto-scrolling when dragging near top or bottom of list
  const edge = 46;
  if (cursor.y < bounds.top + edge) {
    const ratio = Math.max(0, Math.min(1, (bounds.top + edge - cursor.y) / edge));
    list.value.scrollTop -= Math.ceil(3 + ratio * 11);
  } else if (cursor.y > bounds.bottom - edge) {
    const ratio = Math.max(0, Math.min(1, (cursor.y - (bounds.bottom - edge)) / edge));
    list.value.scrollTop += Math.ceil(3 + ratio * 11);
  }

  // Compute live insertion slot based on dragged card's vertical center
  const cardTopInTrack = drag.value.y - bounds.top + list.value.scrollTop;
  const maxSlot = stationaryRows.value.length;
  drag.value.slotIndex = Math.max(0, Math.min(maxSlot, Math.round(cardTopInTrack / rowHeight)));
}

function tick() {
  update();
  frame = requestAnimationFrame(tick);
}

function pointerMove(event: PointerEvent) {
  if (!origin || event.pointerId !== origin.pointer) return;
  cursor = { x: event.clientX, y: event.clientY };
  if (drag.value || Math.hypot(cursor.x - origin.x, cursor.y - origin.y) < 4) return;

  const ids = new Set(props.selected.size ? props.selected : [origin.mod.id]);
  const modRowIndex = props.rows.findIndex(r => r.id === origin!.mod.id);
  let initialSlot = 0;
  for (let i = 0; i < modRowIndex; i++) {
    if (!ids.has(props.rows[i]!.id)) initialSlot++;
  }

  drag.value = {
    x: origin.left,
    y: origin.top,
    width: origin.width,
    mod: origin.mod,
    count: ids.size,
    ids,
    slotIndex: initialSlot,
    initialSlotIndex: initialSlot,
  };
  tick();
}

function clear() {
  origin = undefined;
  cancelAnimationFrame(frame);
  drag.value = undefined;
}

function finish(event: PointerEvent) {
  if (!origin || event.pointerId !== origin.pointer) return;
  update();
  if (drag.value) {
    const targetBefore = stationaryRows.value[drag.value.slotIndex]?.id;
    const moved = drag.value.slotIndex !== drag.value.initialSlotIndex || drag.value.count > 1;
    clear();
    if (moved) {
      suppressFlip = true;
      emit('move', targetBefore);
    }
    return;
  }
  clear();
}

watch(() => props.rows.map(row => row.id), async () => {
  if (suppressFlip) {
    suppressFlip = false;
    return;
  }
  if (!list.value || matchMedia('(prefers-reduced-motion: reduce)').matches) return;
  const before = new Map(Array.from(list.value.querySelectorAll<HTMLElement>('[data-mod]'),
    row => [row.dataset.mod, row.getBoundingClientRect().top]));
  await nextTick();
  for (const row of list.value.querySelectorAll<HTMLElement>('[data-mod]')) {
    const old = before.get(row.dataset.mod);
    if (old === undefined) continue;
    row.getAnimations().forEach(animation => animation.cancel());
    const travel = old - row.getBoundingClientRect().top;
    if (travel) {
      row.animate([{ transform: 'translateY(' + travel + 'px)' }, { transform: 'translateY(0)' }],
        { duration: 180, easing: 'cubic-bezier(0.22, 1, 0.36, 1)' });
    }
  }
});

onBeforeUnmount(clear);
defineExpose({ show(index: number) { virtual.value.scrollToIndex(index, { align: 'center' }); } });

function badgeClass(mod: Mod): string {
  if (!mod.paths.length) return 'badge badge-danger';
  if (mod.copies > 1) return 'badge badge-warn';
  return mod.sources[0] === '工坊' ? 'badge badge-workshop' : 'badge badge-local';
}

function badgeLabel(mod: Mod): string {
  if (!mod.paths.length) return '缺失记录';
  if (mod.copies > 1) return `${mod.copies} 副本`;
  return mod.sources[0] || '本地';
}
</script>

<template>
  <section class="list-shell">
    <div class="list-meta">
      <span class="list-meta-item" title="启用项按从上到下的顺序加载 · 双击行或点击开关可启停">按从上到下顺序加载 · 双击行启停</span>
      <span class="list-meta-item list-meta-right">{{ filtered ? '筛选期间已锁定排序' : '拖动手柄或 Ctrl/Shift 多选排序' }}</span>
    </div>
    <div
      ref="list"
      class="list-scroll"
      :class="{ 'is-dragging': !!drag }"
      role="listbox"
      aria-multiselectable="true"
      aria-label="MOD 列表"
      @pointermove="pointerMove"
      @pointerup="finish"
      @pointercancel="clear"
      @lostpointercapture="clear"
      @keydown.esc="clear"
    >
      <p v-if="!rows.length" class="empty-state">{{ filtered ? '没有符合筛选条件的 MOD' : '未发现已安装的 MOD' }}</p>
      <div class="virtual-track" :style="{ height: trackHeight + 'px' }">
        <!-- Live Landing Slot Placeholder -->
        <div
          v-if="drag"
          class="drag-slot-placeholder"
          :style="{ transform: 'translateY(' + drag.slotIndex * rowHeight + 'px)', height: rowHeight + 'px' }"
          aria-hidden="true"
        >
          <div class="drag-slot-inner">
            <span class="drag-slot-num">#{{ String(drag.slotIndex + 1).padStart(2, '0') }}</span>
            <span class="drag-slot-hint">松开放置于此{{ drag.count > 1 ? `（共 ${drag.count} 项）` : '' }}</span>
          </div>
        </div>

        <div
          v-for="item in virtual.getVirtualItems()"
          :key="String(item.key)"
          class="row-slot"
          :class="{ 'is-shifting': !!drag }"
          :style="{ transform: 'translateY(' + visualTop(item.index, item.start) + 'px)', height: item.size + 'px' }"
        >
          <div
            v-if="stationaryRows[item.index]"
            class="mod-row"
            :data-mod="stationaryRows[item.index].id"
            :class="{
              'is-enabled': stationaryRows[item.index].paths.length && enabled.has(stationaryRows[item.index].id),
              'is-disabled': stationaryRows[item.index].paths.length && !enabled.has(stationaryRows[item.index].id),
              'is-selected': selected.has(stationaryRows[item.index].id),
              'is-missing': !stationaryRows[item.index].paths.length,
            }"
            role="option"
            :aria-selected="selected.has(stationaryRows[item.index].id)"
            tabindex="0"
            @click="emit('select', stationaryRows[item.index].id, $event)"
            @dblclick="emit('toggle', stationaryRows[item.index].id)"
            @keydown.enter.prevent="emit('toggle', stationaryRows[item.index].id)"
            @keydown.space.prevent="emit('select', stationaryRows[item.index].id, $event as unknown as MouseEvent)"
          >
            <span class="row-pos">#{{ String(visualPosition(stationaryRows[item.index], item.index)).padStart(2, '0') }}</span>
            <ModImage :id="stationaryRows[item.index].id" :available="stationaryRows[item.index].cover !== null" />
            <div class="row-main">
              <span class="row-title" :title="stationaryRows[item.index].title">{{ stationaryRows[item.index].title }}</span>
              <span class="row-sub" :title="stationaryRows[item.index].id">{{ stationaryRows[item.index].id }}</span>
            </div>
            <span :class="badgeClass(stationaryRows[item.index])">{{ badgeLabel(stationaryRows[item.index]) }}</span>
            <button
              :disabled="locked || !stationaryRows[item.index].paths.length"
              type="button"
              role="switch"
              :aria-checked="enabled.has(stationaryRows[item.index].id)"
              :aria-label="'启停 ' + stationaryRows[item.index].title"
              class="row-switch"
              @click.stop="emit('toggle', stationaryRows[item.index].id)"
              @dblclick.stop
              @keydown.stop
            ></button>
            <button
              type="button"
              class="drag-grip"
              :disabled="locked || filtered"
              aria-label="拖动排序"
              :title="filtered ? '清除筛选后可拖动排序' : '按住拖动排序'"
              @pointerdown.prevent="begin($event, stationaryRows[item.index])"
              @click.stop
              @keydown.stop
            >
              <Icon name="grip" />
            </button>
          </div>
        </div>
      </div>
    </div>

    <!-- Floating Live Dragged Slot -->
    <Teleport to="body">
      <div
        v-if="drag"
        class="mod-row drag-ghost"
        :class="{
          'is-enabled': drag.mod.paths.length && enabled.has(drag.mod.id),
          'is-disabled': drag.mod.paths.length && !enabled.has(drag.mod.id),
          'is-stacked': drag.count > 1,
        }"
        aria-hidden="true"
        :style="{ left: drag.x + 'px', top: drag.y + 'px', width: drag.width + 'px' }"
      >
        <span class="row-pos">#{{ String(drag.slotIndex + 1).padStart(2, '0') }}</span>
        <ModImage :id="drag.mod.id" :available="drag.mod.cover !== null" />
        <div class="row-main">
          <span class="row-title">{{ drag.mod.title }}</span>
          <span class="row-sub">{{ drag.mod.id }}</span>
        </div>
        <span v-if="drag.count > 1" class="ghost-badge">拖动 {{ drag.count }} 项</span>
        <span v-else :class="badgeClass(drag.mod)">{{ badgeLabel(drag.mod) }}</span>
        <span class="row-switch ghost-switch" :aria-checked="enabled.has(drag.mod.id)"></span>
        <span class="drag-grip is-active-grip"><Icon name="grip" /></span>
      </div>
    </Teleport>
  </section>
</template>
