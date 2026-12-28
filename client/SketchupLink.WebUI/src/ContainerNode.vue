<script setup>
import { computed, inject } from 'vue'
import PanelDrillings from './PanelDrillings.vue'

// One PanelContainer of the current project: its card, panels and nested containers.
// Rendered recursively; state and actions come from App.vue (provide 'containerTree').
defineOptions({ name: 'ContainerNode' })

const props = defineProps({
  container: { type: Object, required: true },
})

const tree = inject('containerTree')
const id = computed(() => props.container.id)
const expanded = computed(() => !!tree.expanded[id.value])
const hidden = computed(() => !!tree.hiddenObjects[id.value])
const size = computed(() => tree.panelSize(id.value))

const EDGE_PRESETS = [0.4, 1, 2]
const EDGE_SIDES = [
  { key: 'edge_front_mm', short: 'Ш1', label: 'Ш1 (передний торец, -Y)' },
  { key: 'edge_back_mm', short: 'Ш2', label: 'Ш2 (задний торец, +Y)' },
  { key: 'edge_left_mm', short: 'В1', label: 'В1 (левый торец, -X)' },
  { key: 'edge_right_mm', short: 'В2', label: 'В2 (правый торец, +X)' },
]
const ROTATE_AXES = [
  { axis: 'x', label: 'X', title: 'Повернуть на 90° вокруг оси X (красной); Shift+клик: −90°' },
  { axis: 'y', label: 'Y', title: 'Повернуть на 90° вокруг оси Y (зелёной); Shift+клик: −90°' },
  { axis: 'z', label: 'Z', title: 'Повернуть на 90° вокруг оси Z (синей); Shift+клик: −90°' },
]

const hasAnyEdge = (panel) => EDGE_SIDES.some((side) => panel[side.key] != null)
const allEdgesMatchActive = (panel) => {
  const active = Number(tree.edgeThicknessMm)
  return EDGE_SIDES.every((side) => panel[side.key] != null && Math.abs(panel[side.key] - active) < 0.001)
}
const edgePreviewStyle = (panel) => {
  const colorFor = (value) => {
    const tier = tree.edgeTier(value)
    if (tier === 'thin') return '#38bdf8'
    if (tier === 'medium') return '#facc15'
    if (tier === 'thick') return '#f43f5e'
    return '#354052'
  }
  const widthFor = (value) => (value == null ? '1px' : value > 1.2 ? '3px' : '2px')
  const styleFor = (value) => (value == null ? 'dashed' : 'solid')
  return {
    borderBottomColor: colorFor(panel.edge_front_mm),
    borderBottomWidth: widthFor(panel.edge_front_mm),
    borderBottomStyle: styleFor(panel.edge_front_mm),
    borderTopColor: colorFor(panel.edge_back_mm),
    borderTopWidth: widthFor(panel.edge_back_mm),
    borderTopStyle: styleFor(panel.edge_back_mm),
    borderLeftColor: colorFor(panel.edge_left_mm),
    borderLeftWidth: widthFor(panel.edge_left_mm),
    borderLeftStyle: styleFor(panel.edge_left_mm),
    borderRightColor: colorFor(panel.edge_right_mm),
    borderRightWidth: widthFor(panel.edge_right_mm),
    borderRightStyle: styleFor(panel.edge_right_mm),
  }
}
const edgePreviewTitle = (panel) => {
  const active = EDGE_SIDES
    .filter((side) => panel[side.key] != null)
    .map((side) => `${side.short}: ${tree.formatEdge(panel[side.key])} мм`)
  return active.length ? `Кромка: ${active.join(', ')}` : 'Без кромки'
}

const drillingStats = (panel) => {
  const list = tree.drillingsForPanel(panel.id)
  const applied = list.filter((d) => d.applied).length
  return { total: list.length, applied }
}
</script>

<template>
  <li class="container-item" :class="{ current: tree.selectedObjectId === container.id, hidden }">
    <div class="group-card container-card" :data-object-id="container.id">
      <button
        class="icon-button"
        type="button"
        :aria-expanded="expanded"
        :aria-label="`${expanded ? 'Свернуть' : 'Развернуть'} контейнер ${container.name}`"
        @click="tree.toggle(container.id)"
      >
        <span class="chevron" :class="{ open: expanded }" aria-hidden="true">▸</span>
      </button>
      <button
        class="container-select"
        type="button"
        :title="`Выбрать «${container.name}» в SketchUp`"
        @click="tree.select(container.id)"
      >
        <span class="color-chip" :style="{ backgroundColor: tree.colorOf(container) }"></span>
        <span class="group-info">
          <span class="container-title">{{ container.name }}</span>
          <span class="container-meta">
            {{ tree.formatPanels(container.panels.length) }}
            <template v-if="container.containers.length">
              · {{ tree.formatContainers(container.containers.length) }}
            </template>
            · {{ container.id }}
            <template v-if="hidden"> · скрыт</template>
            <template v-if="tree.selecting === container.id"> · выбор в SketchUp…</template>
          </span>
        </span>
      </button>
      <div class="container-actions">
        <button
          class="icon-button visibility-button"
          :class="{ 'is-hidden': hidden }"
          type="button"
          :disabled="!!tree.busy || tree.togglingVisibility === container.id"
          :aria-pressed="hidden"
          :title="hidden ? 'Показать контейнер в SketchUp' : 'Скрыть контейнер в SketchUp'"
          :aria-label="`${hidden ? 'Показать' : 'Скрыть'} контейнер ${container.name} в SketchUp`"
          @click="tree.toggleVisibility(container)"
        >
          <svg v-if="hidden" viewBox="0 0 16 16" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
            <path d="M2 2l12 12" />
            <path d="M6.5 6.6a2 2 0 0 0 2.9 2.9" />
            <path d="M3.9 4.5C2.5 5.4 1.6 6.8 1.2 8c1.1 2.7 3.7 4.5 6.8 4.5 1.2 0 2.3-.3 3.3-.8" />
            <path d="M6.3 3.7A7 7 0 0 1 8 3.5c3.1 0 5.7 1.8 6.8 4.5-.4.9-1 1.8-1.7 2.5" />
          </svg>
          <svg v-else viewBox="0 0 16 16" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
            <path d="M1.2 8C2.3 5.3 4.9 3.5 8 3.5s5.7 1.8 6.8 4.5c-1.1 2.7-3.7 4.5-6.8 4.5S2.3 10.7 1.2 8Z" />
            <circle cx="8" cy="8" r="2" />
          </svg>
        </button>
        <button
          class="icon-button edit-button"
          type="button"
          :disabled="!!tree.busy"
          title="Переименовать контейнер"
          :aria-label="`Переименовать контейнер ${container.name}`"
          @click="tree.openRenameForm(container)"
        >
          ✎
        </button>
        <button
          class="icon-button add-button"
          :class="{ active: tree.childFormFor === container.id }"
          type="button"
          :disabled="!!tree.busy"
          :aria-expanded="tree.childFormFor === container.id"
          title="Создать вложенный контейнер"
          :aria-label="`Создать вложенный контейнер в ${container.name}`"
          @click="tree.openChildForm(container.id)"
        >
          <svg viewBox="0 0 16 16" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" aria-hidden="true">
            <path d="M8 3v10" />
            <path d="M3 8h10" />
          </svg>
        </button>
        <button
          class="button button-secondary button-small"
          type="button"
          :disabled="!!tree.busy"
          title="Создать копию контейнера со всем содержимым рядом с исходным"
          @click="tree.copy(container)"
        >
          {{ tree.busy === `copy:${container.id}` ? 'Копирование…' : 'Копировать' }}
        </button>
        <button
          class="icon-button delete-button"
          type="button"
          :disabled="!!tree.busy"
          title="Удалить контейнер со всем содержимым"
          :aria-label="`Удалить контейнер ${container.name}`"
          @click="tree.deleteContainer(container)"
        >
          <svg viewBox="0 0 16 16" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" aria-hidden="true">
            <path d="M3 8h10" />
          </svg>
        </button>
      </div>
    </div>

    <div v-if="expanded || tree.childFormFor === container.id || tree.renameFormFor === container.id" class="container-body">
      <form
        v-if="tree.renameFormFor === container.id"
        class="child-form"
        @submit.prevent="tree.renameContainer(container)"
      >
        <input
          v-model="tree.renameName"
          class="text-input"
          type="text"
          maxlength="200"
          placeholder="Название контейнера"
          aria-label="Новое название контейнера"
          @keydown.escape="tree.closeRenameForm()"
        />
        <button
          class="button button-primary button-small"
          type="submit"
          :disabled="!!tree.busy || !tree.renameName.trim()"
        >
          {{ tree.busy === `rename-container:${container.id}` ? 'Сохранение…' : 'Сохранить' }}
        </button>
        <button class="button button-secondary button-small" type="button" @click="tree.closeRenameForm()">
          Отмена
        </button>
      </form>

      <form
        v-if="tree.childFormFor === container.id"
        class="child-form"
        @submit.prevent="tree.addContainer(container)"
      >
        <input
          v-model="tree.childName"
          class="text-input"
          type="text"
          maxlength="200"
          placeholder="Название вложенного контейнера"
          aria-label="Название вложенного контейнера"
          @keydown.escape="tree.closeChildForm()"
        />
        <button class="button button-primary button-small" type="submit" :disabled="!!tree.busy">
          {{ tree.busy === `add-container:${container.id}` ? 'Создание…' : 'Создать' }}
        </button>
        <button class="button button-secondary button-small" type="button" @click="tree.closeChildForm()">
          Отмена
        </button>
      </form>

      <template v-if="expanded">
        <form class="panel-form" @submit.prevent="tree.addPanel(container)">
          <span class="panel-form-label">Новая панель, мм:</span>
          <label class="size-field">
            <span>Ш</span>
            <input v-model.number="size.width_mm" class="text-input size-input" type="number" min="1" step="any" aria-label="Ширина панели, мм" />
          </label>
          <label class="size-field">
            <span>В</span>
            <input v-model.number="size.height_mm" class="text-input size-input" type="number" min="1" step="any" aria-label="Высота панели, мм" />
          </label>
          <label class="size-field">
            <span>Т</span>
            <input v-model.number="size.thickness_mm" class="text-input size-input" type="number" min="1" step="any" aria-label="Толщина панели, мм" />
          </label>
          <button
            class="button button-secondary button-small"
            type="submit"
            :disabled="!!tree.busy || !tree.isValidSize(size)"
            title="Создать панель этого размера в контейнере в SketchUp"
          >
            {{ tree.busy === `add-panel:${container.id}` ? 'Добавление…' : '+ Панель' }}
          </button>
        </form>

        <div v-if="container.panels.length" class="edge-toolbar">
          <span class="panel-form-label">Кромка для добавления, мм:</span>
          <div class="edge-presets" role="group" aria-label="Стандартная толщина кромки">
            <button
              v-for="preset in EDGE_PRESETS"
              :key="preset"
              class="edge-preset-btn"
              :class="[`tier-${tree.edgeTier(preset)}`, { active: Math.abs(Number(tree.edgeThicknessMm) - preset) < 0.001 }]"
              type="button"
              @click="tree.edgeThicknessMm = preset"
            >
              {{ tree.formatEdge(preset) }}
            </button>
          </div>
          <input
            v-model.number="tree.edgeThicknessMm"
            class="text-input edge-input"
            type="number"
            min="0.1"
            max="50"
            step="0.1"
            aria-label="Толщина кромки, мм"
            title="Толщина кромки, мм (от 0,1 до 50)"
          />
        </div>

        <div v-if="container.panels.length" class="panel-table-wrap">
          <table class="panel-table">
            <thead>
              <tr>
                <th scope="col">#</th>
                <th scope="col">Ш × В × Т, мм</th>
                <th scope="col">Кромка</th>
                <th scope="col">Поворот 90°</th>
                <th scope="col">Присадка</th>
                <th scope="col" class="panel-vis-col" aria-label="Видимость"></th>
              </tr>
            </thead>
            <tbody>
              <template v-for="(panel, index) in container.panels" :key="panel.id">
              <tr
                :data-object-id="panel.id"
                :class="{
                  current: tree.selectedObjectId === panel.id,
                  hidden: !!tree.hiddenObjects[panel.id],
                  'panel-updating': !!tree.panelBusy[panel.id],
                }"
                tabindex="0"
                title="Выбрать панель в SketchUp"
                @click="tree.select(panel.id)"
                @keydown.enter.prevent="tree.select(panel.id)"
              >
                <td class="panel-index">{{ index + 1 }}</td>
                <td class="numeric">
                  <div class="panel-size-main">{{ tree.formatSize(panel) }}</div>
                  <div
                    v-if="tree.formatCutSize(panel)"
                    class="panel-size-cut"
                    title="Размер заготовки под распил (с вычетом толщины кромки)"
                  >
                    пил {{ tree.formatCutSize(panel) }}
                  </div>
                </td>
                <td class="edge-cell-td">
                  <div class="edge-cell">
                    <span
                      class="edge-preview"
                      :style="edgePreviewStyle(panel)"
                      :title="edgePreviewTitle(panel)"
                      aria-hidden="true"
                    ></span>
                    <div class="edge-buttons" role="group" aria-label="Кромка по сторонам панели">
                      <button
                        v-for="side in EDGE_SIDES"
                        :key="side.key"
                        class="edge-btn"
                        :class="panel[side.key] != null ? ['has-edge', `tier-${tree.edgeTier(panel[side.key])}`] : 'no-edge'"
                        type="button"
                        :disabled="!!tree.busy || !!tree.panelBusy[panel.id]"
                        :title="panel[side.key] != null
                          ? `Убрать кромку ${tree.formatEdge(panel[side.key])} мм — ${side.label}`
                          : `Добавить кромку ${tree.formatEdge(tree.edgeThicknessMm)} мм — ${side.label}`"
                        :aria-label="panel[side.key] != null
                          ? `Убрать кромку ${tree.formatEdge(panel[side.key])} мм со стороны ${side.short}`
                          : `Добавить кромку ${tree.formatEdge(tree.edgeThicknessMm)} мм на сторону ${side.short}`"
                        @click.stop="tree.togglePanelEdge(container, panel, side.key)"
                      >
                        <template v-if="panel[side.key] != null">
                          <span class="edge-side-code">{{ side.short }}</span>
                          <span class="edge-side-val">{{ tree.formatEdge(panel[side.key]) }}</span>
                          <span class="edge-side-x" aria-hidden="true">×</span>
                        </template>
                        <template v-else>
                          <span class="edge-side-plus" aria-hidden="true">+</span>
                          <span class="edge-side-code">{{ side.short }}</span>
                        </template>
                      </button>
                      <button
                        class="edge-batch-btn edge-batch-all"
                        type="button"
                        :disabled="!!tree.busy || !!tree.panelBusy[panel.id] || !tree.isValidEdgeThickness(tree.edgeThicknessMm) || allEdgesMatchActive(panel)"
                        :title="`Добавить кромку ${tree.formatEdge(tree.edgeThicknessMm)} мм на все 4 торца`"
                        aria-label="Добавить кромку на все 4 торца"
                        @click.stop="tree.addAllPanelEdges(container, panel)"
                      >
                        +4
                      </button>
                      <button
                        v-if="hasAnyEdge(panel)"
                        class="edge-batch-btn edge-batch-clear"
                        type="button"
                        :disabled="!!tree.busy || !!tree.panelBusy[panel.id]"
                        title="Удалить всю кромку с панели"
                        aria-label="Удалить всю кромку с панели"
                        @click.stop="tree.clearPanelEdges(container, panel)"
                      >
                        ×
                      </button>
                    </div>
                  </div>
                </td>
                <td class="rotate-cell-td">
                  <div class="rotate-buttons" role="group" aria-label="Повернуть панель на 90 градусов">
                    <button
                      v-for="item in ROTATE_AXES"
                      :key="item.axis"
                      class="rotate-btn"
                      :class="`axis-${item.axis}`"
                      type="button"
                      :disabled="!!tree.busy || !!tree.panelBusy[panel.id]"
                      :title="item.title"
                      :aria-label="`Повернуть панель на 90 градусов вокруг оси ${item.label}`"
                      @click.stop="tree.rotatePanel(container, panel, item.axis, $event.shiftKey ? -90 : 90)"
                    >
                      <svg viewBox="0 0 16 16" width="12" height="12" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                        <path d="M13 8a5 5 0 1 1-1.5-3.6" />
                        <path d="M13 2.5v3h-3" />
                      </svg>
                      <span>{{ item.label }}</span>
                    </button>
                  </div>
                </td>
                <td class="drilling-cell-td">
                  <button
                    class="drilling-toggle-btn"
                    :class="{
                      open: !!tree.panelExpanded[panel.id],
                      'has-drillings': drillingStats(panel).total > 0,
                      'all-applied': drillingStats(panel).total > 0 && drillingStats(panel).applied === drillingStats(panel).total,
                    }"
                    type="button"
                    :aria-expanded="!!tree.panelExpanded[panel.id]"
                    :title="drillingStats(panel).total
                      ? `Присадка: ${drillingStats(panel).total} (применено ${drillingStats(panel).applied})`
                      : 'Открыть присадку панели'"
                    @click.stop="tree.togglePanel(panel.id)"
                  >
                    <span class="chevron" :class="{ open: !!tree.panelExpanded[panel.id] }" aria-hidden="true">▸</span>
                    <span v-if="drillingStats(panel).total > 0">
                      {{ drillingStats(panel).total }}<template v-if="drillingStats(panel).applied > 0"> ({{ drillingStats(panel).applied }}✓)</template>
                    </span>
                    <span v-else>+</span>
                  </button>
                </td>
                <td class="panel-vis-col">
                  <button
                    class="icon-button visibility-button panel-visibility-button"
                    :class="{ 'is-hidden': !!tree.hiddenObjects[panel.id] }"
                    type="button"
                    :disabled="!!tree.busy || tree.togglingVisibility === panel.id"
                    :aria-pressed="!!tree.hiddenObjects[panel.id]"
                    :title="tree.hiddenObjects[panel.id] ? 'Показать панель в SketchUp' : 'Скрыть панель в SketchUp'"
                    :aria-label="`${tree.hiddenObjects[panel.id] ? 'Показать' : 'Скрыть'} панель ${index + 1} в SketchUp`"
                    @click.stop="tree.toggleVisibility(panel)"
                  >
                    <svg v-if="tree.hiddenObjects[panel.id]" viewBox="0 0 16 16" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                      <path d="M2 2l12 12" />
                      <path d="M6.5 6.6a2 2 0 0 0 2.9 2.9" />
                      <path d="M3.9 4.5C2.5 5.4 1.6 6.8 1.2 8c1.1 2.7 3.7 4.5 6.8 4.5 1.2 0 2.3-.3 3.3-.8" />
                      <path d="M6.3 3.7A7 7 0 0 1 8 3.5c3.1 0 5.7 1.8 6.8 4.5-.4.9-1 1.8-1.7 2.5" />
                    </svg>
                    <svg v-else viewBox="0 0 16 16" width="15" height="15" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                      <path d="M1.2 8C2.3 5.3 4.9 3.5 8 3.5s5.7 1.8 6.8 4.5c-1.1 2.7-3.7 4.5-6.8 4.5S2.3 10.7 1.2 8Z" />
                      <circle cx="8" cy="8" r="2" />
                    </svg>
                  </button>
                </td>
              </tr>
              <tr v-if="tree.panelExpanded[panel.id]" class="drilling-subtree-row">
                <td colspan="6" class="drilling-subtree-td">
                  <PanelDrillings :panel="panel" />
                </td>
              </tr>
              </template>
            </tbody>
          </table>
        </div>
        <p v-else-if="container.containers.length === 0" class="panel-empty">Контейнер пуст.</p>

        <ul v-if="container.containers.length" class="container-children">
          <ContainerNode v-for="child in container.containers" :key="child.id" :container="child" />
        </ul>
      </template>
    </div>
  </li>
</template>
