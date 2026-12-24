<script setup>
import { computed, inject } from 'vue'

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
</script>

<template>
  <li class="container-item" :class="{ current: tree.selectedObjectId === container.id, hidden }">
    <div class="group-card container-card">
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

        <div v-if="container.panels.length" class="panel-table-wrap">
          <table class="panel-table">
            <thead>
              <tr>
                <th scope="col">#</th>
                <th scope="col">Ш × В × Т, мм</th>
                <th scope="col">Положение X; Y; Z, мм</th>
                <th scope="col">ID</th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="(panel, index) in container.panels"
                :key="panel.id"
                :class="{ current: tree.selectedObjectId === panel.id }"
                tabindex="0"
                title="Выбрать панель в SketchUp"
                @click="tree.select(panel.id)"
                @keydown.enter.prevent="tree.select(panel.id)"
              >
                <td>{{ index + 1 }}</td>
                <td class="numeric">{{ tree.formatSize(panel) }}</td>
                <td class="numeric">{{ tree.formatPosition(panel) }}</td>
                <td class="panel-id">{{ panel.id }}</td>
              </tr>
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
