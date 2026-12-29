<script setup>
import { computed, nextTick, onMounted, onUnmounted, provide, reactive, ref, watch } from 'vue'
import ContainerNode from './ContainerNode.vue'

const projects = ref([])
// The current project survives reopening the dialog; ?project=<id> opens a given one.
const SELECTED_PROJECT_KEY = 'sketchupLink.selectedProject'
const selectedId = ref(
  new URLSearchParams(window.location.search).get('project') ??
    localStorage.getItem(SELECTED_PROJECT_KEY) ??
    '',
)
watch(selectedId, (id) => {
  if (id) localStorage.setItem(SELECTED_PROJECT_KEY, id)
  else localStorage.removeItem(SELECTED_PROJECT_KEY)
})
const selectedProject = ref(null)
const newProjectName = ref('')
const addingContainer = ref(false)
const newContainerName = ref('')
const newContainerInput = ref(null)
// Size of the next panel for every PanelContainer, in millimetres.
const DEFAULT_PANEL_SIZE = { width_mm: 600, height_mm: 400, thickness_mm: 18 }
const panelSizes = reactive({})
const panelSize = (containerId) => (panelSizes[containerId] ??= { ...DEFAULT_PANEL_SIZE })
const isValidSize = (size) =>
  [size.width_mm, size.height_mm, size.thickness_mm].every((value) => Number(value) > 0)

// Active edge banding thickness (mm) applied when adding banding to a panel side.
const EDGE_THICKNESS_KEY = 'sketchupLink.edgeThicknessMm'
const storedEdgeThickness = Number(localStorage.getItem(EDGE_THICKNESS_KEY))
const edgeThicknessMm = ref(
  Number.isFinite(storedEdgeThickness) && storedEdgeThickness >= 0.1 && storedEdgeThickness <= 50
    ? storedEdgeThickness
    : 0.4,
)
watch(edgeThicknessMm, (value) => {
  const num = Number(value)
  if (Number.isFinite(num) && num >= 0.1 && num <= 50) {
    localStorage.setItem(EDGE_THICKNESS_KEY, String(num))
  }
})
const isValidEdgeThickness = (value) => {
  const num = Number(value)
  return Number.isFinite(num) && num >= 0.1 && num <= 50
}
const panelBusy = reactive({})
const loading = ref(false)
const busy = ref('')
const error = ref('')
const notice = ref('')
// Changes arrive through the sync status stream; the poll is a fallback.
const REFRESH_INTERVAL_MS = 10_000
let refreshTimer = 0

const selectedSummary = computed(() =>
  projects.value.find((project) => project.id === selectedId.value) ?? null,
)

function plural(count, one, few, many) {
  const lastTwoDigits = count % 100
  const lastDigit = count % 10
  if (lastTwoDigits >= 11 && lastTwoDigits <= 14) return `${count} ${many}`
  if (lastDigit === 1) return `${count} ${one}`
  if (lastDigit >= 2 && lastDigit <= 4) return `${count} ${few}`
  return `${count} ${many}`
}

const formatContainers = (count) => plural(count, 'контейнер', 'контейнера', 'контейнеров')
const formatPanels = (count) => plural(count, 'панель', 'панели', 'панелей')
const formatDate = (value) => new Date(value).toLocaleString('ru-RU', {
  dateStyle: 'short',
  timeStyle: 'short',
})

async function request(url, options = {}) {
  const response = await fetch(url, options)
  if (!response.ok) {
    const body = await response.json().catch(() => null)
    throw new Error(body?.detail ?? body?.title ?? `Ошибка сервера (${response.status})`)
  }
  return response.status === 204 ? null : response.json()
}

async function run(action, task) {
  busy.value = action
  error.value = ''
  notice.value = ''
  try {
    await task()
  } catch (caught) {
    error.value = caught.message
  } finally {
    busy.value = ''
  }
}

async function loadProjects() {
  loading.value = true
  error.value = ''
  try {
    const result = await request('/api/projects')
    projects.value = result.items
    if (selectedId.value && !projects.value.some((project) => project.id === selectedId.value)) {
      selectProject('')
    } else if (selectedId.value) {
      await loadSelectedProject()
    }
  } catch (caught) {
    error.value = caught.message
  } finally {
    loading.value = false
  }
}

// Background refresh: keeps messages and does not run while an action is in progress.
async function refreshSilently() {
  if (busy.value || loading.value || document.hidden) return
  try {
    const result = await request('/api/projects')
    projects.value = result.items
    if (selectedId.value && projects.value.some((project) => project.id === selectedId.value)) {
      await loadSelectedProject()
    } else if (selectedId.value) {
      selectedId.value = ''
      selectedProject.value = null
    }
  } catch {
    // The next refresh or a manual one will show the error.
  }
}

async function loadSelectedProject() {
  selectedProject.value = selectedId.value
    ? await request(`/api/projects/${encodeURIComponent(selectedId.value)}`)
    : null
}

async function selectProject(id) {
  selectedId.value = id
  selectedProject.value = null
  selectedObjectId.value = ''
  clearHiddenObjects()
  cancelRenameProject()
  closeAddContainerForm()
  closeChildForm()
  closeRenameForm()
  if (id) {
    await run('select', loadSelectedProject)
  }
}

function createProject() {
  const name = newProjectName.value.trim()
  if (!name) return

  return run('create', async () => {
    const project = await request('/api/projects', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ name }),
    })
    newProjectName.value = ''
    await loadProjects()
    await selectProject(project.id)
    notice.value = `Создан проект «${project.name}»`
  })
}

function loadIntoSketchup(project) {
  return run(`load:${project.id}`, async () => {
    const result = await request(`/api/projects/${encodeURIComponent(project.id)}/load`, {
      method: 'POST',
    })
    clearHiddenObjects()
    notice.value = `Проект «${project.name}» загружен в SketchUp: ` +
      `${formatContainers(result.container_count)}, ${formatPanels(result.panel_count)}`
  })
}

function unloadFromSketchup(project) {
  return run(`unload:${project.id}`, async () => {
    const result = await request(`/api/projects/${encodeURIComponent(project.id)}/unload`, {
      method: 'POST',
    })
    if (project.id === selectedId.value) {
      selectedObjectId.value = ''
      clearHiddenObjects()
    }
    notice.value = result.container_count === 0
      ? `Проекта «${project.name}» нет в активной модели SketchUp.`
      : `Проект «${project.name}» выгружен из SketchUp: ` +
        `${formatContainers(result.container_count)}, ${formatPanels(result.panel_count)}. ` +
        'В базе данные сохранены.'
  })
}

function saveProject(project) {
  return run(`save:${project.id}`, async () => {
    const saved = await request(`/api/projects/${encodeURIComponent(project.id)}/save`, {
      method: 'POST',
    })
    const all = saved.panel_containers.flatMap(allContainers)
    const panelCount = all.reduce((sum, container) => sum + container.panels.length, 0)
    notice.value = `Проект «${saved.name}» сохранён: ` +
      `${formatContainers(all.length)}, ${formatPanels(panelCount)}. ` +
      'Дальше изменения в SketchUp сохраняются автоматически.'
    selectedId.value = saved.id
    selectedProject.value = saved
    await loadProjects()
  })
}

// A container and all nested ones.
const allContainers = (container) => [container, ...container.containers.flatMap(allContainers)]

const projectUrl = () => `/api/projects/${encodeURIComponent(selectedId.value)}`
const containerUrl = (container) => `${projectUrl()}/panel-containers/${encodeURIComponent(container.id)}`
const postJson = (url, body) =>
  request(url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify(body) })

// Top-level container (without a parent) or a nested one inside parent.
function addContainer(parent = null) {
  const name = (parent ? childName.value : newContainerName.value).trim()
  return run(parent ? `add-container:${parent.id}` : 'add-container', async () => {
    const result = await postJson(`${projectUrl()}/panel-containers`, {
      name: name || null,
      parent_id: parent?.id ?? null,
    })
    selectedProject.value = result.project
    if (parent) {
      expanded[parent.id] = true
      closeChildForm()
      notice.value = `В «${parent.name}» создан контейнер «${result.panel_container.name}».`
    } else {
      closeAddContainerForm()
      containersCollapsed.value = false
      localStorage.setItem(CONTAINERS_COLLAPSED_KEY, '0')
      notice.value = `Контейнер «${result.panel_container.name}» создан в начале координат SketchUp. ` +
        'Переместите его на место — положение сохранится автоматически.'
    }
    await loadProjects()
  })
}

function addPanel(container) {
  const size = panelSize(container.id)
  return run(`add-panel:${container.id}`, async () => {
    const result = await postJson(`${containerUrl(container)}/panels`, {
      width_mm: Number(size.width_mm),
      height_mm: Number(size.height_mm),
      thickness_mm: Number(size.thickness_mm),
    })
    selectedProject.value = result.project
    expanded[container.id] = true
    notice.value = `В контейнер «${result.panel_container.name}» добавлена панель ` +
      `${size.width_mm}×${size.height_mm}×${size.thickness_mm} мм`
    await loadProjects()
  })
}

// --- Current project: rename, container tree, panels, selection in SketchUp
const editingProjectName = ref(false)
const projectNameDraft = ref('')

function startRenameProject() {
  if (!selectedSummary.value) return
  projectNameDraft.value = selectedSummary.value.name
  editingProjectName.value = true
}

function cancelRenameProject() {
  editingProjectName.value = false
  projectNameDraft.value = ''
}

function renameProject() {
  const name = projectNameDraft.value.trim()
  if (!name || !selectedSummary.value) return
  if (name === selectedSummary.value.name) {
    cancelRenameProject()
    return
  }

  return run('rename-project', async () => {
    const updated = await postJson(`${projectUrl()}/save-properties`, { name })
    if (selectedProject.value) {
      selectedProject.value = {
        ...selectedProject.value,
        name: updated.name,
        updated_at: updated.updated_at,
      }
    }
    cancelRenameProject()
    notice.value = `Проект переименован в «${updated.name}»`
    await loadProjects()
  })
}

const CONTAINERS_COLLAPSED_KEY = 'sketchupLink.containersCollapsed'
const containersCollapsed = ref(localStorage.getItem(CONTAINERS_COLLAPSED_KEY) === '1')
const expanded = reactive({})
const panelExpanded = reactive({})
const openDrillingHoles = reactive({})
const hiddenObjects = reactive({})
const selectedObjectId = ref('')
const selecting = ref('')
const togglingVisibility = ref('')
// The container whose "+ Контейнер" form is open.
const childFormFor = ref('')
const childName = ref('')
// The container whose rename form is open.
const renameFormFor = ref('')
const renameName = ref('')

function toggleContainers() {
  containersCollapsed.value = !containersCollapsed.value
  localStorage.setItem(CONTAINERS_COLLAPSED_KEY, containersCollapsed.value ? '1' : '0')
}

async function openAddContainerForm() {
  closeChildForm()
  closeRenameForm()
  newContainerName.value = ''
  addingContainer.value = true
  await nextTick()
  newContainerInput.value?.focus()
}

function closeAddContainerForm() {
  addingContainer.value = false
  newContainerName.value = ''
}

const toggle = (id) => { expanded[id] = !expanded[id] }
const togglePanel = (id) => { panelExpanded[id] = !panelExpanded[id] }
const drillingsForPanel = (panelId) =>
  (selectedProject.value?.drillings ?? []).filter((item) => item.panel_id === panelId)
function openChildForm(id) {
  closeAddContainerForm()
  closeRenameForm()
  childFormFor.value = childFormFor.value === id ? '' : id
  childName.value = ''
}
function closeChildForm() {
  childFormFor.value = ''
  childName.value = ''
}
function openRenameForm(container) {
  closeAddContainerForm()
  closeChildForm()
  if (renameFormFor.value === container.id) {
    closeRenameForm()
    return
  }
  renameFormFor.value = container.id
  renameName.value = container.name
}
function closeRenameForm() {
  renameFormFor.value = ''
  renameName.value = ''
}

function renameContainer(container) {
  const name = renameName.value.trim()
  if (!name) return
  if (name === container.name) {
    closeRenameForm()
    return
  }

  return run(`rename-container:${container.id}`, async () => {
    const project = await postJson(`${containerUrl(container)}/save-properties`, { name })
    selectedProject.value = project
    closeRenameForm()
    notice.value = `Контейнер переименован в «${name}»`
    await loadProjects()
  })
}

const DEFAULT_PANEL_FACES = [
  { number: 1, code: 'Ш1', label: 'Торец Ш1 (-Y)', kind: 'edge', edge_mm: null },
  { number: 2, code: 'Ш2', label: 'Торец Ш2 (+Y)', kind: 'edge', edge_mm: null },
  { number: 3, code: 'В1', label: 'Торец В1 (-X)', kind: 'edge', edge_mm: null },
  { number: 4, code: 'В2', label: 'Торец В2 (+X)', kind: 'edge', edge_mm: null },
  { number: 5, code: 'Верх', label: 'Верхняя пласть (+Z)', kind: 'face', edge_mm: null },
  { number: 6, code: 'Низ', label: 'Нижняя пласть (-Z)', kind: 'face', edge_mm: null },
]

const panelFaces = (panel) => (panel?.faces?.length === 6 ? panel.faces : DEFAULT_PANEL_FACES)
const panelEdgeFaces = (panel) => panelFaces(panel).filter((face) => face.kind === 'edge')
const panelFaceEdge = (panel, faceNumber) =>
  panelFaces(panel).find((face) => face.number === faceNumber)?.edge_mm ?? null

const formatNumber = (value) => Number(value.toFixed(1)).toLocaleString('ru-RU')
const formatEdge = (value) => Number(Number(value).toFixed(2)).toLocaleString('ru-RU')
const formatSize = (panel) =>
  `${formatNumber(panel.width_mm)} × ${formatNumber(panel.height_mm)} × ${formatNumber(panel.thickness_mm)}`
const formatCutSize = (panel) => {
  const h1H2 = (panelFaceEdge(panel, 3) ?? 0) + (panelFaceEdge(panel, 4) ?? 0)
  const w1W2 = (panelFaceEdge(panel, 1) ?? 0) + (panelFaceEdge(panel, 2) ?? 0)
  if (h1H2 <= 0 && w1W2 <= 0) return ''
  const cutW = panel.width_mm - h1H2
  const cutH = panel.height_mm - w1W2
  return `${formatNumber(cutW)} × ${formatNumber(cutH)}`
}
const edgeTier = (thickness) => {
  const value = Number(thickness)
  if (!Number.isFinite(value) || value <= 0) return ''
  if (value <= 0.6) return 'thin'
  if (value <= 1.2) return 'medium'
  return 'thick'
}
const colorOf = (container) =>
  container.color?.startsWith('#') ? container.color : container.color ? `rgb(${container.color})` : '#8993a2'

async function runPanelAction(panelId, task) {
  panelBusy[panelId] = true
  error.value = ''
  try {
    await task()
  } catch (caught) {
    error.value = caught.message
  } finally {
    delete panelBusy[panelId]
  }
}

function isSelectionWithinPanel(project, objectId, panelId) {
  if (!objectId || !panelId) return false
  if (objectId === panelId) return true
  const holeMatch = /^(.+):hole:(\d+)$/.exec(objectId)
  const drillingId = holeMatch ? holeMatch[1] : objectId
  const drilling = project?.drillings?.find((item) => item.id === drillingId)
  if (!drilling || drilling.panel_id !== panelId) return false
  if (holeMatch) {
    const holeIndex = Number(holeMatch[2])
    return holeIndex >= 0 && holeIndex < (drilling.holes?.length ?? 0)
  }
  return true
}

function applyProjectUpdate(project, fallbackObjectId, preservePanelId = null) {
  selectedProject.value = project
  if (!preservePanelId || !isSelectionWithinPanel(project, selectedObjectId.value, preservePanelId)) {
    selectedObjectId.value = fallbackObjectId
  }
  const summary = projects.value.find((item) => item.id === project.id)
  if (summary) summary.updated_at = project.updated_at
}

function updatePanelFaces(container, panel, faceUpdates) {
  return runPanelAction(panel.id, async () => {
    const project = await postJson(
      `${containerUrl(container)}/panels/${encodeURIComponent(panel.id)}/faces`,
      { faces: faceUpdates },
    )
    applyProjectUpdate(project, panel.id, panel.id)
  })
}

function togglePanelFaceEdge(container, panel, faceNumber) {
  const current = panelFaceEdge(panel, faceNumber)
  if (current == null && !isValidEdgeThickness(edgeThicknessMm.value)) {
    error.value = 'Укажите толщину кромки от 0,1 до 50 мм.'
    return
  }
  return updatePanelFaces(container, panel, [
    { number: faceNumber, edge_mm: current == null ? Number(edgeThicknessMm.value) : null },
  ])
}

function addAllPanelEdges(container, panel) {
  if (!isValidEdgeThickness(edgeThicknessMm.value)) {
    error.value = 'Укажите толщину кромки от 0,1 до 50 мм.'
    return
  }
  const thickness = Number(edgeThicknessMm.value)
  return updatePanelFaces(
    container,
    panel,
    panelEdgeFaces(panel).map((face) => ({ number: face.number, edge_mm: thickness })),
  )
}

function clearPanelEdges(container, panel) {
  return updatePanelFaces(
    container,
    panel,
    panelEdgeFaces(panel).map((face) => ({ number: face.number, edge_mm: null })),
  )
}

function rotatePanel(container, panel, axis, angleDeg = 90) {
  return runPanelAction(panel.id, async () => {
    const project = await postJson(
      `${containerUrl(container)}/panels/${encodeURIComponent(panel.id)}/rotate`,
      { axis, angle_deg: angleDeg },
    )
    applyProjectUpdate(project, panel.id, panel.id)
  })
}

async function createDrilling(panel, payload) {
  let succeeded = false
  await runPanelAction(panel.id, async () => {
    const result = await postJson(`${projectUrl()}/drillings`, payload)
    applyProjectUpdate(result.project, panel.id, panel.id)
    panelExpanded[panel.id] = true
    succeeded = true
  })
  return succeeded
}

async function updateDrilling(drilling, payload) {
  let succeeded = false
  await runPanelAction(drilling.panel_id, async () => {
    const project = await request(
      `${projectUrl()}/drillings/${encodeURIComponent(drilling.id)}`,
      {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload),
      },
    )
    applyProjectUpdate(project, drilling.id, drilling.panel_id)
    succeeded = true
  })
  return succeeded
}

function applyDrilling(drilling, applied) {
  return runPanelAction(drilling.panel_id, async () => {
    const project = await postJson(
      `${projectUrl()}/drillings/${encodeURIComponent(drilling.id)}/apply`,
      { applied },
    )
    applyProjectUpdate(project, drilling.id, drilling.panel_id)
  })
}

function applyPanelDrillings(panel, applied) {
  return runPanelAction(panel.id, async () => {
    const project = await postJson(
      `${projectUrl()}/panels/${encodeURIComponent(panel.id)}/drillings/apply`,
      { applied },
    )
    applyProjectUpdate(project, panel.id, panel.id)
  })
}

function deleteDrilling(drilling) {
  return runPanelAction(drilling.panel_id, async () => {
    const project = await request(
      `${projectUrl()}/drillings/${encodeURIComponent(drilling.id)}`,
      { method: 'DELETE' },
    )
    applyProjectUpdate(project, drilling.panel_id, drilling.panel_id)
  })
}

function clearHiddenObjects() {
  for (const key of Object.keys(hiddenObjects)) {
    delete hiddenObjects[key]
  }
}

// Hides or shows a PanelContainer or panel group in SketchUp. Does not block other actions.
async function toggleVisibilityInSketchup(target) {
  const id = target.id
  togglingVisibility.value = id
  error.value = ''
  try {
    const result = await postJson('/api/sketchup/visibility', {
      id,
      visible: Boolean(hiddenObjects[id]),
    })
    hiddenObjects[id] = !result.visible
  } catch (caught) {
    error.value = caught.message
  } finally {
    if (togglingVisibility.value === id) togglingVisibility.value = ''
  }
}

// Makes the PanelContainer (or panel) current in SketchUp. Does not block other actions.
async function selectInSketchup(id) {
  selectedObjectId.value = id
  selecting.value = id
  error.value = ''
  try {
    await postJson('/api/sketchup/select', { id })
  } catch (caught) {
    error.value = caught.message
  } finally {
    if (selecting.value === id) selecting.value = ''
  }
}

function copyContainer(container) {
  return run(`copy:${container.id}`, async () => {
    const result = await postJson(`${containerUrl(container)}/copy`, {})
    const copy = result.panel_container
    selectedProject.value = result.project
    selectedObjectId.value = copy.id
    containersCollapsed.value = false
    const content = allContainers(copy)
    notice.value = `Создана копия «${copy.name}» ` +
      `(${formatPanels(content.reduce((sum, item) => sum + item.panels.length, 0))}` +
      `${content.length > 1 ? `, вложенных контейнеров: ${content.length - 1}` : ''}) ` +
      'рядом с исходным. Она выбрана в SketchUp.'
    await loadProjects()
  })
}

function deleteContainer(container) {
  const subtree = allContainers(container)
  const panelCount = subtree.reduce((sum, item) => sum + item.panels.length, 0)
  const nestedCount = subtree.length - 1
  const details = [
    nestedCount > 0 ? `вложенных контейнеров: ${nestedCount}` : null,
    panelCount > 0 ? formatPanels(panelCount) : null,
  ].filter(Boolean).join(', ')
  const prompt = details
    ? `Удалить контейнер «${container.name}» (${details}) из проекта и SketchUp?`
    : `Удалить контейнер «${container.name}» из проекта и SketchUp?`
  if (!window.confirm(prompt)) {
    return
  }

  return run(`delete-container:${container.id}`, async () => {
    const project = await request(containerUrl(container), { method: 'DELETE' })
    const removedIds = new Set(
      subtree.flatMap((item) => [item.id, ...item.panels.map((panel) => panel.id)]),
    )
    for (const item of subtree) {
      delete expanded[item.id]
    }
    for (const id of removedIds) {
      delete hiddenObjects[id]
    }
    if (removedIds.has(selectedObjectId.value)) selectedObjectId.value = ''
    if (removedIds.has(childFormFor.value)) closeChildForm()
    if (removedIds.has(renameFormFor.value)) closeRenameForm()

    selectedProject.value = project
    notice.value = `Контейнер «${container.name}» удалён`
    await loadProjects()
  })
}

function saveSelectedContainer() {
  return run('save', async () => {
    const result = await postJson(`${projectUrl()}/save-selected-panel-container`, {})
    selectedProject.value = result.project
    notice.value = `${result.created ? 'Добавлен' : 'Обновлён'} контейнер «${result.panel_container.name}»`
    await loadProjects()
  })
}

provide('containerTree', reactive({
  busy,
  panelBusy,
  selectedObjectId,
  selecting,
  expanded,
  panelExpanded,
  openDrillingHoles,
  hiddenObjects,
  togglingVisibility,
  childFormFor,
  childName,
  renameFormFor,
  renameName,
  panelSize,
  isValidSize,
  edgeThicknessMm,
  isValidEdgeThickness,
  toggle,
  togglePanel,
  drillingsForPanel,
  openChildForm,
  closeChildForm,
  openRenameForm,
  closeRenameForm,
  select: selectInSketchup,
  toggleVisibility: toggleVisibilityInSketchup,
  addPanel,
  addContainer,
  renameContainer,
  deleteContainer,
  copy: copyContainer,
  panelFaces,
  panelEdgeFaces,
  panelFaceEdge,
  togglePanelFaceEdge,
  addAllPanelEdges,
  clearPanelEdges,
  rotatePanel,
  createDrilling,
  updateDrilling,
  applyDrilling,
  applyPanelDrillings,
  deleteDrilling,
  colorOf,
  formatPanels,
  formatContainers,
  formatNumber,
  formatSize,
  formatCutSize,
  formatEdge,
  edgeTier,
}))

function deleteProject(project) {
  if (!window.confirm(`Удалить проект «${project.name}» из базы? Модель в SketchUp не изменится.`)) {
    return
  }

  return run('delete', async () => {
    await request(`/api/projects/${encodeURIComponent(project.id)}`, { method: 'DELETE' })
    if (selectedId.value === project.id) {
      selectedId.value = ''
      selectedProject.value = null
    }
    notice.value = `Проект «${project.name}» удалён`
    await loadProjects()
  })
}

// --- Sync indicator -------------------------------------------------------
// The server pushes the SketchUp → PostgreSQL sync status (Server-Sent Events).
const syncStatus = ref(null)
const syncConnected = ref(false)
const MIN_SYNCING_MS = 700 // keep "syncing" visible long enough to notice
let syncEvents = null
let selectionEvents = null
let syncingShownAt = 0
let pendingStatusTimer = 0
let latestSketchupSelection = null

function findAncestorContainerIds(containers, targetId, ancestors = []) {
  for (const container of containers ?? []) {
    if (container.id === targetId) return ancestors
    if (container.panels?.some((panel) => panel.id === targetId)) {
      return [...ancestors, container.id]
    }
    const found = findAncestorContainerIds(container.containers, targetId, [...ancestors, container.id])
    if (found) return found
  }
  return null
}

async function applySketchupSelection(selection) {
  latestSketchupSelection = selection
  const objectId = selection?.object_id ?? ''
  const projectId = selection?.project_id ?? ''

  if (!objectId) {
    selectedObjectId.value = ''
    return
  }

  if (projectId && !projects.value.some((project) => project.id === projectId)) {
    const result = await request('/api/projects').catch(() => null)
    if (result) projects.value = result.items
  }

  if (projectId && selectedId.value !== projectId && projects.value.some((project) => project.id === projectId)) {
    selectedId.value = projectId
    await loadSelectedProject().catch(() => null)
  }

  const holeMatch = /^(.+):hole:(\d+)$/.exec(objectId)
  const targetDrillingId = holeMatch ? holeMatch[1] : objectId
  const drillingMatch = selectedProject.value?.drillings?.find((item) => item.id === targetDrillingId)
  const lookupId = drillingMatch ? drillingMatch.panel_id : objectId

  let ancestors = findAncestorContainerIds(selectedProject.value?.panel_containers, lookupId)
  if (!ancestors && selectedId.value) {
    await loadSelectedProject().catch(() => null)
    const reloadedDrilling = selectedProject.value?.drillings?.find((item) => item.id === targetDrillingId)
    const targetPanelId = reloadedDrilling ? reloadedDrilling.panel_id : objectId
    ancestors = findAncestorContainerIds(selectedProject.value?.panel_containers, targetPanelId)
    if (reloadedDrilling) {
      panelExpanded[reloadedDrilling.panel_id] = true
      if (holeMatch) openDrillingHoles[reloadedDrilling.id] = true
    }
  } else if (drillingMatch) {
    panelExpanded[drillingMatch.panel_id] = true
    if (holeMatch) openDrillingHoles[drillingMatch.id] = true
  }

  if (ancestors) {
    if (containersCollapsed.value) {
      containersCollapsed.value = false
      localStorage.setItem(CONTAINERS_COLLAPSED_KEY, '0')
    }
    for (const containerId of ancestors) {
      expanded[containerId] = true
    }
  }

  selectedObjectId.value = objectId
  await nextTick()
  const element = document.querySelector(`[data-object-id="${CSS.escape(objectId)}"]`)
  element?.scrollIntoView({ block: 'nearest', behavior: 'smooth' })
}

function connectSelectionEvents() {
  if (!window.EventSource) return
  selectionEvents = new EventSource('/api/sketchup/selection/stream')
  selectionEvents.addEventListener('selection', (event) => {
    applySketchupSelection(JSON.parse(event.data))
  })
}

const SYNC_LABELS = {
  idle: 'Синхронизировано',
  syncing: 'Синхронизация…',
  saved: 'Сохранено',
  error: 'Ошибка сохранения',
}

const syncState = computed(() => (syncConnected.value ? syncStatus.value?.state ?? 'idle' : 'offline'))
const syncLabel = computed(() =>
  syncState.value === 'offline' ? 'Нет связи с сервером' : SYNC_LABELS[syncState.value],
)
const syncMessage = computed(() =>
  syncState.value === 'offline'
    ? 'Сервер SketchUp Link недоступен — состояние синхронизации неизвестно'
    : syncStatus.value?.message ?? '',
)
const lastSaved = computed(() => {
  const value = syncStatus.value?.last_saved_at
  return value ? new Date(value).toLocaleTimeString('ru-RU') : ''
})

function applySyncStatus(status) {
  window.clearTimeout(pendingStatusTimer)
  const previous = syncStatus.value?.state
  if (status.state === 'syncing') {
    syncingShownAt = Date.now()
  } else if (previous === 'syncing') {
    const wait = MIN_SYNCING_MS - (Date.now() - syncingShownAt)
    if (wait > 0) {
      pendingStatusTimer = window.setTimeout(() => applySyncStatus(status), wait)
      return
    }
  }

  syncStatus.value = status
  // A sync changed the database: show the new content without waiting for the poll.
  if (status.state === 'saved' && previous !== undefined) {
    refreshSilently()
  }
}

function connectSyncEvents() {
  if (!window.EventSource) return
  syncEvents = new EventSource('/api/sketchup/sync-status/stream')
  syncEvents.onopen = () => { syncConnected.value = true }
  syncEvents.onerror = () => { syncConnected.value = false } // EventSource reconnects itself
  syncEvents.addEventListener('status', (event) => {
    syncConnected.value = true
    applySyncStatus(JSON.parse(event.data))
  })
}

onMounted(async () => {
  connectSyncEvents()
  connectSelectionEvents()
  await loadProjects()
  if (latestSketchupSelection?.object_id) {
    await applySketchupSelection(latestSketchupSelection)
  }
  refreshTimer = window.setInterval(refreshSilently, REFRESH_INTERVAL_MS)
})
onUnmounted(() => {
  window.clearInterval(refreshTimer)
  window.clearTimeout(pendingStatusTimer)
  syncEvents?.close()
  selectionEvents?.close()
})
</script>

<template>
  <main class="page">
    <header class="topbar">
      <div>
        <p class="eyebrow">SKETCHUP LINK</p>
        <h1>Проекты</h1>
      </div>
      <div class="topbar-actions">
        <span
          class="sync-indicator"
          :class="`sync-${syncState}`"
          role="status"
          :title="syncMessage"
        >
          <span class="sync-dot" aria-hidden="true"></span>
          {{ syncLabel }}
        </span>
        <button class="button button-secondary" :disabled="loading" @click="loadProjects">
          Обновить список
        </button>
      </div>
    </header>

    <p v-if="notice" class="message message-success" role="status">{{ notice }}</p>
    <p v-if="error" class="message message-error" role="alert">{{ error }}</p>

    <section class="panel panel-projects" aria-labelledby="projects-title">
      <form class="panel-header create-form" @submit.prevent="createProject">
        <div>
          <h2 id="projects-title">Проекты в базе</h2>
          <p>Проекты в PostgreSQL. Выберите проект, чтобы работать с его контейнерами панелей.</p>
        </div>
        <div class="create-controls">
          <input
            v-model="newProjectName"
            class="text-input"
            type="text"
            maxlength="200"
            placeholder="Название проекта"
            aria-label="Название нового проекта"
          />
          <button class="button button-primary" type="submit" :disabled="!!busy || !newProjectName.trim()">
            Создать
          </button>
        </div>
      </form>

      <div class="repository" aria-live="polite">
        <p v-if="loading && projects.length === 0" class="empty-state">Загрузка проектов…</p>
        <p v-else-if="projects.length === 0" class="empty-state">
          Проектов пока нет. Создайте проект и добавьте в него контейнеры панелей.
        </p>

        <ul v-else class="group-list">
          <li
            v-for="project in projects"
            :key="project.id"
            class="group-card project-card"
            :class="{ selected: project.id === selectedId }"
          >
            <button
              class="project-select"
              type="button"
              :aria-pressed="project.id === selectedId"
              @click="selectProject(project.id)"
            >
              <span class="group-info">
                <span class="project-title">{{ project.name }}</span>
                <span class="project-meta">
                  {{ formatContainers(project.container_count) }} ·
                  {{ formatPanels(project.panel_count) }} ·
                  изменён {{ formatDate(project.updated_at) }}
                </span>
              </span>
            </button>
            <div class="project-actions">
              <button
                class="button button-primary button-small button-with-icon"
                type="button"
                :disabled="!!busy || project.container_count === 0"
                title="Загрузить контейнеры и панели проекта в SketchUp"
                :aria-label="`Загрузить проект ${project.name} в SketchUp`"
                @click="loadIntoSketchup(project)"
              >
                <svg viewBox="0 0 16 16" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                  <path d="M8 2.5v9.5" />
                  <path d="M4.2 8.5 8 12.3l3.8-3.8" />
                  <path d="M3 14h10" />
                </svg>
                <span>{{ busy === `load:${project.id}` ? 'Загрузка…' : 'Загрузить' }}</span>
              </button>
              <button
                class="button button-secondary button-small button-with-icon"
                type="button"
                :disabled="!!busy"
                title="Выгрузить (убрать) проект из модели SketchUp. Данные в базе сохранятся."
                :aria-label="`Выгрузить проект ${project.name} из SketchUp`"
                @click="unloadFromSketchup(project)"
              >
                <svg viewBox="0 0 16 16" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
                  <path d="M8 13.5V4" />
                  <path d="M4.2 7.5 8 3.7l3.8 3.8" />
                  <path d="M3 2h10" />
                </svg>
                <span>{{ busy === `unload:${project.id}` ? 'Выгрузка…' : 'Выгрузить' }}</span>
              </button>
              <button
                class="button button-secondary button-small"
                type="button"
                :disabled="!!busy"
                title="Записать проект из модели SketchUp на сервер и включить автосохранение"
                @click="saveProject(project)"
              >
                {{ busy === `save:${project.id}` ? 'Сохранение…' : 'Сохранить' }}
              </button>
              <button
                class="button button-danger button-small"
                type="button"
                :disabled="!!busy"
                :aria-label="`Удалить проект ${project.name}`"
                @click="deleteProject(project)"
              >
                Удалить
              </button>
            </div>
          </li>
        </ul>
      </div>
    </section>

    <section v-if="selectedSummary" class="panel panel-current" aria-labelledby="current-title">
      <div class="panel-header">
        <div>
          <p class="eyebrow">ТЕКУЩИЙ ПРОЕКТ</p>
          <form v-if="editingProjectName" class="rename-form" @submit.prevent="renameProject">
            <input
              v-model="projectNameDraft"
              class="text-input"
              type="text"
              maxlength="200"
              placeholder="Название проекта"
              aria-label="Новое название проекта"
              @keydown.escape="cancelRenameProject"
            />
            <button
              class="button button-primary button-small"
              type="submit"
              :disabled="!!busy || !projectNameDraft.trim()"
            >
              {{ busy === 'rename-project' ? 'Сохранение…' : 'Сохранить' }}
            </button>
            <button class="button button-secondary button-small" type="button" @click="cancelRenameProject">
              Отмена
            </button>
          </form>
          <div v-else class="title-row">
            <h2 id="current-title">{{ selectedSummary.name }}</h2>
            <button
              class="icon-button edit-button"
              type="button"
              :disabled="!!busy"
              title="Переименовать проект"
              aria-label="Переименовать проект"
              @click="startRenameProject"
            >
              ✎
            </button>
          </div>
          <p>
            {{ formatContainers(selectedSummary.container_count) }} ·
            {{ formatPanels(selectedSummary.panel_count) }} ·
            изменён {{ formatDate(selectedSummary.updated_at) }}
          </p>
        </div>
        <button
          class="button button-secondary"
          :disabled="!!busy"
          title="Выберите в SketchUp контейнер или объект внутри него; сохраняется внешний контейнер со всем содержимым"
          @click="saveSelectedContainer"
        >
          {{ busy === 'save' ? 'Сохранение…' : 'Сохранить выбранный в SU контейнер' }}
        </button>
      </div>

      <div class="containers-section">
        <div class="section-bar">
          <button
            class="collapse-toggle"
            type="button"
            :aria-expanded="!containersCollapsed"
            aria-controls="panel-container-list"
            @click="toggleContainers"
          >
            <span class="chevron" :class="{ open: !containersCollapsed }" aria-hidden="true">▸</span>
            Контейнеры панелей
            <span class="count-badge">{{ selectedProject?.panel_containers.length ?? selectedSummary.container_count }}</span>
          </button>
          <button
            v-if="!addingContainer"
            class="button button-primary button-small"
            type="button"
            :disabled="!!busy"
            @click="openAddContainerForm"
          >
            Добавить контейнер
          </button>
        </div>

        <form v-if="addingContainer" class="add-container-form" @submit.prevent="addContainer()">
          <div class="add-container-controls">
            <input
              ref="newContainerInput"
              v-model="newContainerName"
              class="text-input"
              type="text"
              maxlength="200"
              placeholder="Название контейнера"
              aria-label="Название нового контейнера панелей"
              @keydown.escape="closeAddContainerForm"
            />
            <button class="button button-primary button-small" type="submit" :disabled="!!busy">
              {{ busy === 'add-container' ? 'Создание…' : 'Создать' }}
            </button>
            <button class="button button-secondary button-small" type="button" @click="closeAddContainerForm">
              Отмена
            </button>
          </div>
          <span class="hint">Размеры — в мм. Новый контейнер появится в начале координат SketchUp.</span>
        </form>

        <p v-if="!containersCollapsed" class="hint section-hint">
          Нажмите на контейнер или панель, чтобы выбрать их в SketchUp.
        </p>

        <div v-show="!containersCollapsed" id="panel-container-list" class="repository">
          <p v-if="!selectedProject" class="empty-state">Загрузка состава…</p>
          <p v-else-if="selectedProject.panel_containers.length === 0" class="empty-state">
            В проекте пока нет контейнеров.
          </p>
          <ul v-else class="group-list">
            <ContainerNode
              v-for="container in selectedProject.panel_containers"
              :key="container.id"
              :container="container"
            />
          </ul>
        </div>
      </div>
    </section>
  </main>

  <footer class="status-bar" :class="`sync-${syncState}`" aria-live="polite">
    <span class="sync-dot" aria-hidden="true"></span>
    <span class="status-text">{{ syncMessage || 'Ожидание изменений в SketchUp' }}</span>
    <span v-if="lastSaved" class="status-time">последнее сохранение {{ lastSaved }}</span>
  </footer>
</template>
