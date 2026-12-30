<script setup>
import { computed, inject } from 'vue'
import PanelDrillings from './PanelDrillings.vue'
import PanelCutouts from './PanelCutouts.vue'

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
const ROTATE_AXES = [
  { axis: 'x', label: 'X', title: 'Повернуть на 90° вокруг оси X (красной); Shift+клик: −90°' },
  { axis: 'y', label: 'Y', title: 'Повернуть на 90° вокруг оси Y (зелёной); Shift+клик: −90°' },
  { axis: 'z', label: 'Z', title: 'Повернуть на 90° вокруг оси Z (синей); Shift+клик: −90°' },
]

const hasAnyEdge = (panel) => tree.panelEdgeFaces(panel).some((face) => face.edge_mm != null)
const allEdgesMatchActive = (panel) => {
  const active = Number(tree.edgeThicknessMm)
  return tree.panelEdgeFaces(panel).every(
    (face) => face.edge_mm != null && Math.abs(face.edge_mm - active) < 0.001,
  )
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
  const e1 = tree.panelFaceEdge(panel, 1) // Ш1 (-Y)
  const e2 = tree.panelFaceEdge(panel, 2) // Ш2 (+Y)
  const e3 = tree.panelFaceEdge(panel, 3) // В1 (-X)
  const e4 = tree.panelFaceEdge(panel, 4) // В2 (+X)
  return {
    borderBottomColor: colorFor(e1),
    borderBottomWidth: widthFor(e1),
    borderBottomStyle: styleFor(e1),
    borderTopColor: colorFor(e2),
    borderTopWidth: widthFor(e2),
    borderTopStyle: styleFor(e2),
    borderLeftColor: colorFor(e3),
    borderLeftWidth: widthFor(e3),
    borderLeftStyle: styleFor(e3),
    borderRightColor: colorFor(e4),
    borderRightWidth: widthFor(e4),
    borderRightStyle: styleFor(e4),
  }
}
const EDGE_CYCLE_ORDER = [1, 2, 3, 4] // Ш1 -> Ш2 -> В1 -> В2
const EDGE_CODES = { 1: 'Ш1', 2: 'Ш2', 3: 'В1', 4: 'В2' }

const selectedEdgeFace = (panel) => {
  const prefix = `${panel.id}:face:`
  if (!tree.selectedObjectId?.startsWith(prefix)) return null
  const num = Number(tree.selectedObjectId.slice(prefix.length))
  return EDGE_CYCLE_ORDER.includes(num) ? num : null
}

const cycleSelectEdgeFace = (panel) => {
  const current = selectedEdgeFace(panel)
  const idx = current == null ? -1 : EDGE_CYCLE_ORDER.indexOf(current)
  const nextFace = EDGE_CYCLE_ORDER[(idx + 1) % EDGE_CYCLE_ORDER.length]
  tree.select(`${panel.id}:face:${nextFace}`)
}

const edgePreviewTitle = (panel) => {
  const active = tree.panelEdgeFaces(panel)
    .filter((face) => face.edge_mm != null)
    .map((face) => `${face.number} (${face.code}): ${tree.formatEdge(face.edge_mm)} мм`)
  const edgeSummary = active.length ? `Кромка: ${active.join(', ')}` : 'Без кромки'
  const current = selectedEdgeFace(panel)
  const next = EDGE_CYCLE_ORDER[(current == null ? 0 : (EDGE_CYCLE_ORDER.indexOf(current) + 1) % EDGE_CYCLE_ORDER.length)]
  const cycleHint = current != null
    ? `Выбрана грань ${current} (${EDGE_CODES[current]}) в SketchUp · клик: выбрать ${next} (${EDGE_CODES[next]})`
    : 'Клик: по очереди выделять грани в SketchUp (Ш1 → Ш2 → В1 → В2)'
  return `${edgeSummary}\n${cycleHint}`
}

const drillingStats = (panel) => {
  const list = tree.drillingsForPanel(panel.id)
  const applied = list.filter((d) => d.applied).length
  return { total: list.length, applied }
}

const cutoutStats = (panel) => {
  const list = tree.cutoutsForPanel(panel.id)
  const applied = list.filter((c) => c.applied).length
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
          title="Создать чертёж LayOut для этого контейнера и сохранить в PostgreSQL"
          @click="tree.generateLayoutDrawing(container)"
        >
          {{ tree.busy === `layout:${container.id}` ? 'LayOut…' : 'LayOut' }}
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
          <span class="panel-form-label">Новая панель:</span>
          <input
            v-model="size.name"
            class="text-input panel-name-input"
            type="text"
            maxlength="200"
            placeholder="Название (необяз.)"
            aria-label="Название панели (необязательно)"
          />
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
                <th scope="col" class="panel-index-col">#</th>
                <th scope="col" class="panel-name-col">Название</th>
                <th scope="col" class="panel-size-col">Ш × В × Т, мм</th>
                <th scope="col" class="edge-cell-col">Кромка</th>
                <th scope="col" class="rotate-cell-col">Поворот 90°</th>
                <th scope="col" class="drilling-cell-col">Присадка</th>
                <th scope="col" class="drilling-cell-col">Вырезы</th>
                <th scope="col" class="panel-vis-col" aria-label="Видимость"></th>
              </tr>
            </thead>
            <tbody>
              <template v-for="(panel, index) in container.panels" :key="panel.id">
              <tr
                :data-object-id="panel.id"
                :class="{
                  current: tree.selectedObjectId === panel.id || selectedEdgeFace(panel) !== null,
                  hidden: !!tree.hiddenObjects[panel.id],
                  'panel-updating': !!tree.panelBusy[panel.id],
                }"
                tabindex="0"
                :title="`Выбрать панель «${panel.name}» в SketchUp`"
                @click="tree.select(panel.id)"
                @keydown.enter.prevent="tree.select(panel.id)"
              >
                <td class="panel-index">{{ index + 1 }}</td>
                <td class="panel-name-td">
                  <form
                    v-if="tree.renamingPanelId === panel.id"
                    class="panel-rename-form"
                    @submit.prevent="tree.renamePanel(container, panel)"
                    @click.stop
                  >
                    <input
                      v-model="tree.panelRenameDraft"
                      data-panel-rename-input
                      class="text-input panel-rename-input"
                      type="text"
                      maxlength="200"
                      placeholder="Название панели"
                      aria-label="Новое название панели"
                      @keydown.escape.stop="tree.closePanelRename()"
                    />
                    <button
                      class="button button-primary button-tiny"
                      type="submit"
                      :disabled="!!tree.busy || !!tree.panelBusy[panel.id] || !tree.panelRenameDraft.trim()"
                      title="Сохранить название"
                      aria-label="Сохранить название панели"
                    >
                      ✓
                    </button>
                    <button
                      class="button button-secondary button-tiny"
                      type="button"
                      title="Отмена"
                      aria-label="Отменить переименование панели"
                      @click.stop="tree.closePanelRename()"
                    >
                      ×
                    </button>
                  </form>
                  <div v-else class="panel-name-cell">
                    <span
                      class="panel-name-text"
                      :title="panel.name"
                      @dblclick.stop="tree.openPanelRename(panel)"
                    >
                      {{ panel.name }}
                    </span>
                    <button
                      class="icon-button edit-button panel-edit-button"
                      type="button"
                      :disabled="!!tree.busy || !!tree.panelBusy[panel.id]"
                      title="Переименовать панель"
                      :aria-label="`Переименовать панель ${panel.name}`"
                      @click.stop="tree.openPanelRename(panel)"
                    >
                      ✎
                    </button>
                  </div>
                </td>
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
                    <button
                      class="edge-preview-btn"
                      :class="selectedEdgeFace(panel) ? `selected-face-${selectedEdgeFace(panel)}` : ''"
                      type="button"
                      :title="edgePreviewTitle(panel)"
                      :aria-label="selectedEdgeFace(panel)
                        ? `Выделена грань ${EDGE_CODES[selectedEdgeFace(panel)]}; нажать для выделения следующей грани`
                        : 'По очереди выделять грани в SketchUp: Ш1, Ш2, В1, В2'"
                      @click.stop="cycleSelectEdgeFace(panel)"
                    >
                      <span
                        class="edge-preview"
                        :style="edgePreviewStyle(panel)"
                        aria-hidden="true"
                      ></span>
                    </button>
                    <div class="edge-buttons" role="group" aria-label="Кромка по граням панели (1–4)">
                      <button
                        v-for="face in tree.panelEdgeFaces(panel)"
                        :key="face.number"
                        class="edge-btn"
                        :class="[
                          face.edge_mm != null ? ['has-edge', `tier-${tree.edgeTier(face.edge_mm)}`] : 'no-edge',
                          { 'is-selected-face': selectedEdgeFace(panel) === face.number },
                        ]"
                        type="button"
                        :disabled="!!tree.busy || !!tree.panelBusy[panel.id]"
                        :title="face.edge_mm != null
                          ? `Убрать кромку ${tree.formatEdge(face.edge_mm)} мм — грань ${face.number}: ${face.label}`
                          : `Добавить кромку ${tree.formatEdge(tree.edgeThicknessMm)} мм — грань ${face.number}: ${face.label}`"
                        :aria-label="face.edge_mm != null
                          ? `Убрать кромку ${tree.formatEdge(face.edge_mm)} мм с грани ${face.number} (${face.code})`
                          : `Добавить кромку ${tree.formatEdge(tree.edgeThicknessMm)} мм на грань ${face.number} (${face.code})`"
                        @click.stop="tree.togglePanelFaceEdge(container, panel, face.number)"
                      >
                        <template v-if="face.edge_mm != null">
                          <span class="edge-side-code">{{ face.code }}</span>
                          <span class="edge-side-val">{{ tree.formatEdge(face.edge_mm) }}</span>
                          <span class="edge-side-x" aria-hidden="true">×</span>
                        </template>
                        <template v-else>
                          <span class="edge-side-plus" aria-hidden="true">+</span>
                          <span class="edge-side-code">{{ face.code }}</span>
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
                      open: tree.panelExpanded[panel.id] === 'drillings',
                      'has-drillings': drillingStats(panel).total > 0,
                      'all-applied': drillingStats(panel).total > 0 && drillingStats(panel).applied === drillingStats(panel).total,
                    }"
                    type="button"
                    :aria-expanded="tree.panelExpanded[panel.id] === 'drillings'"
                    :title="drillingStats(panel).total
                      ? `Присадка: ${drillingStats(panel).total} (применено ${drillingStats(panel).applied})`
                      : 'Открыть присадку панели'"
                    @click.stop="tree.togglePanel(panel.id, 'drillings')"
                  >
                    <span class="chevron" :class="{ open: tree.panelExpanded[panel.id] === 'drillings' }" aria-hidden="true">▸</span>
                    <span v-if="drillingStats(panel).total > 0">
                      {{ drillingStats(panel).total }}<template v-if="drillingStats(panel).applied > 0"> ({{ drillingStats(panel).applied }}✓)</template>
                    </span>
                    <span v-else>+</span>
                  </button>
                </td>
                <td class="drilling-cell-td">
                  <button
                    class="drilling-toggle-btn cutout-toggle-btn"
                    :class="{
                      open: tree.panelExpanded[panel.id] === 'cutouts',
                      'has-cutouts': cutoutStats(panel).total > 0,
                      'all-applied': cutoutStats(panel).total > 0 && cutoutStats(panel).applied === cutoutStats(panel).total,
                    }"
                    type="button"
                    :aria-expanded="tree.panelExpanded[panel.id] === 'cutouts'"
                    :title="cutoutStats(panel).total
                      ? `Вырезы: ${cutoutStats(panel).total} (применено ${cutoutStats(panel).applied})`
                      : 'Открыть вырезы панели (скругления, пазы)'"
                    @click.stop="tree.togglePanel(panel.id, 'cutouts')"
                  >
                    <span class="chevron" :class="{ open: tree.panelExpanded[panel.id] === 'cutouts' }" aria-hidden="true">▸</span>
                    <span v-if="cutoutStats(panel).total > 0">
                      {{ cutoutStats(panel).total }}<template v-if="cutoutStats(panel).applied > 0"> ({{ cutoutStats(panel).applied }}✓)</template>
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
                    :aria-label="`${tree.hiddenObjects[panel.id] ? 'Показать' : 'Скрыть'} панель ${panel.name || index + 1} в SketchUp`"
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
                <td colspan="8" class="drilling-subtree-td">
                  <PanelCutouts v-if="tree.panelExpanded[panel.id] === 'cutouts'" :container="container" :panel="panel" />
                  <PanelDrillings v-else :container="container" :panel="panel" />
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
