<script setup lang="ts">
import { computed, ref } from 'vue';
import type { HistoryEntry, Mod } from './bridge';
import { renderBbcode } from './bbcode';
import ModImage from './ModImage.vue';
import Icon from './Icon.vue';

const props = defineProps<{
  open: boolean;
  reviewing: boolean;
  tab: 'all' | 'enabled' | 'missing' | 'history';
  info?: Mod;
  historyDetail?: HistoryEntry;
  enabled: Set<string>;
  position?: number;
  activeCount: number;
  addedCount: number;
  removedCount: number;
  reorderedCount: number;
  clearedCount: number;
  dirty: boolean;
  busy: boolean;
}>();

const emit = defineEmits<{
  close: [];
  cancelReview: [];
  openDiff: [];
  apply: [];
  openFolder: [path: string];
  openWorkshop: [workshopId: string];
  remove: [];
  clearRecord: [id: string];
  forgetHistory: [];
}>();

const copiedId = ref(false);

const workshopId = computed(() => {
  if (!props.info) return null;
  for (let i = 0; i < props.info.paths.length; i++) {
    if (props.info.sources[i] === '工坊') {
      const seg = props.info.paths[i]!.replace(/[\\/]+$/, '').split(/[\\/]/).pop();
      if (seg && /^\d+$/.test(seg)) return seg;
    }
  }
  return null;
});

const descriptionHtml = computed(() => (props.info?.description ? renderBbcode(props.info.description) : ''));

async function copyId(id: string) {
  try {
    await navigator.clipboard.writeText(id);
    copiedId.value = true;
    setTimeout(() => { copiedId.value = false; }, 1400);
  } catch {
    // Clipboard unavailable
  }
}
</script>

<template>
  <div v-if="open" class="drawer-backdrop" aria-hidden="true" @click="emit('close')"></div>

  <aside class="inspector-card" :class="{ 'is-open': open, 'is-reviewing': reviewing }">
    <header class="inspector-head">
      <div class="inspector-head-title">
        <span class="diamond-dot" :class="{ active: reviewing || !!info || !!historyDetail }" aria-hidden="true"></span>
        <strong>{{ reviewing ? '确认应用变更' : tab === 'history' ? '历史档案' : 'MOD 档案' }}</strong>
      </div>
      <div class="inspector-head-right">
        <span class="eyebrow">{{ reviewing ? 'REVIEW' : 'ARCHIVE' }}</span>
        <button
          type="button"
          class="btn-ghost btn-icon drawer-close-btn"
          aria-label="收起档案"
          title="收起档案 (Esc)"
          @click="emit('close')"
        >
          <Icon name="close" :size="12" />
        </button>
      </div>
    </header>

    <!-- Mode 1: Inline Review Panel -->
    <div v-if="reviewing" class="review-panel">
      <p class="muted review-hint">请核对以下加载队列改动。确认前请确保《废墟图书馆》游戏已关闭。</p>
      <div class="review-summary-card">
        <div class="review-stat-row">
          <span class="muted">生效模组总数</span>
          <strong class="stat-gold">{{ activeCount }} 项</strong>
        </div>
        <div class="review-stat-row">
          <span class="muted">新增启用</span>
          <strong :class="addedCount ? 'stat-success' : 'stat-faint'">+{{ addedCount }}</strong>
        </div>
        <div class="review-stat-row">
          <span class="muted">停用模组</span>
          <strong :class="removedCount ? 'stat-danger' : 'stat-faint'">-{{ removedCount }}</strong>
        </div>
        <div class="review-stat-row">
          <span class="muted">加载序号变动</span>
          <strong :class="reorderedCount ? 'stat-gold' : 'stat-faint'">{{ reorderedCount }} 项</strong>
        </div>
        <div v-if="clearedCount" class="review-stat-row">
          <span class="muted">清除缺失记录</span>
          <strong class="stat-warn">{{ clearedCount }} 项</strong>
        </div>
        <button class="btn-secondary review-diff-btn" :disabled="busy" @click="emit('openDiff')">查看前后队列差异</button>
      </div>
      <div class="review-actions">
        <button class="btn-ghost" :disabled="busy" @click="emit('cancelReview')">返回编辑</button>
        <button class="btn-primary" :disabled="busy" @click="emit('apply')">确认应用</button>
      </div>
    </div>

    <!-- Mode 2: History Detail -->
    <template v-else-if="tab === 'history'">
      <div v-if="historyDetail" class="inspector-scroll">
        <div class="archive-body">
          <div class="archive-title-block">
            <span class="badge badge-local">卸载历史</span>
            <h2>{{ historyDetail.title }}</h2>
          </div>
          <div class="archive-quick-actions">
            <button class="btn-secondary" @click="copyId(historyDetail.id)">
              <Icon name="copy" :size="13" />
              <span>{{ copiedId ? '已复制 ID' : '复制包 ID' }}</span>
            </button>
            <button v-if="historyDetail.workshopId" class="btn-secondary" @click="emit('openWorkshop', historyDetail.workshopId)">
              <Icon name="external" :size="13" />
              <span>工坊页</span>
            </button>
          </div>
          <dl class="facts-grid">
            <dt>包 ID</dt><dd><code>{{ historyDetail.id }}</code></dd>
            <dt>来源</dt><dd>{{ historyDetail.source }}</dd>
            <template v-if="historyDetail.workshopId"><dt>工坊 ID</dt><dd><code>{{ historyDetail.workshopId }}</code></dd></template>
            <dt>记录时间</dt><dd>{{ new Date(historyDetail.missingSince).toLocaleString() }}</dd>
          </dl>
          <div class="path-card">
            <div class="path-card-head"><span>最后已知路径</span></div>
            <span class="path-text">{{ historyDetail.path }}</span>
          </div>
          <p v-if="historyDetail.outcome" class="muted">{{ historyDetail.outcome }}</p>
        </div>
      </div>
      <div v-else class="inspector-empty">
        <div class="inspector-empty-icon" aria-hidden="true"></div>
        <span>选择一条历史记录查看档案</span>
      </div>
      <div v-if="historyDetail" class="inspector-footer">
        <button class="btn-danger-outline" :disabled="dirty || busy" @click="emit('forgetHistory')">清除此条历史记录</button>
      </div>
    </template>

    <!-- Mode 3: Active MOD Archive Detail -->
    <template v-else>
      <Transition name="fade" mode="out-in">
        <div v-if="info" :key="info.id" class="inspector-scroll">
          <div class="archive-body">
            <ModImage :id="info.id" :available="info.cover !== null" detail />

            <div class="archive-title-block">
              <span
                class="badge"
                :class="!info.paths.length ? 'badge-danger' : enabled.has(info.id) ? 'badge-active' : 'badge-local'"
              >
                {{ !info.paths.length ? '缺少安装目录' : enabled.has(info.id) ? `已启用 · #${position}` : `已停用 · #${position}` }}
              </span>
              <h2>{{ info.title }}</h2>
            </div>

            <div class="archive-quick-actions">
              <button v-if="info.paths.length" class="btn-secondary" @click="emit('openFolder', info.paths[0]!)">
                <Icon name="folder" :size="13" />
                <span>打开目录</span>
              </button>
              <button class="btn-secondary" @click="copyId(info.id)">
                <Icon name="copy" :size="13" />
                <span>{{ copiedId ? '已复制' : '复制包 ID' }}</span>
              </button>
              <button v-if="workshopId" class="btn-secondary" @click="emit('openWorkshop', workshopId)">
                <Icon name="external" :size="13" />
                <span>工坊页</span>
              </button>
            </div>

            <dl class="facts-grid">
              <dt>包 ID</dt><dd><code>{{ info.id }}</code></dd>
              <dt>安装来源</dt><dd>{{ [...new Set(info.sources)].join(' · ') || '未知' }}</dd>
              <dt>副本数量</dt><dd>{{ info.paths.length }} 个</dd>
            </dl>

            <p v-if="!info.paths.length" class="text-danger">
              {{ enabled.has(info.id) ? '磁盘缺少此目录，但游戏配置仍标记为启用。' : '磁盘缺少此目录，但游戏配置仍保留此条目。' }}
            </p>
            <p v-else-if="info.copies > 1" class="text-warn">检测到多个相同包 ID 的目录副本，它们共享同一启停项。</p>

            <div v-if="descriptionHtml" class="bb-description" v-html="descriptionHtml"></div>

            <div v-if="info.paths.length" class="path-list">
              <div v-for="(path, index) in info.paths" :key="path" class="path-card">
                <div class="path-card-head">
                  <strong>{{ info.paths.length > 1 ? `${info.sources[index]}副本 #${index + 1}` : '安装路径' }}</strong>
                  <div class="path-card-actions">
                    <span class="path-card-source">{{ info.sources[index] }}</span>
                    <button
                      v-if="info.paths.length > 1"
                      type="button"
                      class="btn-ghost path-card-open"
                      title="打开此副本目录"
                      @click="emit('openFolder', path)"
                    >
                      <Icon name="folder" :size="12" />
                      <span>打开</span>
                    </button>
                  </div>
                </div>
                <span class="path-text">{{ path }}</span>
              </div>
            </div>
          </div>
        </div>

        <div v-else key="empty" class="inspector-empty">
          <div class="inspector-empty-icon" aria-hidden="true"></div>
          <span>选择一个 MOD 查看档案</span>
          <small>点击列表行查看封面、简介、安装路径与移除选项</small>
        </div>
      </Transition>

      <div v-if="info" class="inspector-footer">
        <button v-if="!info.paths.length" class="btn-secondary" :disabled="busy" @click="emit('clearRecord', info.id)">清除当前缺失记录</button>
        <button v-else class="btn-danger-outline" :disabled="dirty || busy" @click="emit('remove')">
          <Icon name="trash" :size="13" />
          <span>移除此 MOD…</span>
        </button>
        <small v-if="dirty && info.paths.length" class="muted">请先应用或放弃待处理修改，再执行移除操作。</small>
      </div>
    </template>
  </aside>
</template>
