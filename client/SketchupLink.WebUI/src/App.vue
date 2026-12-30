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
// Size and optional name of the next panel for every PanelContainer, in millimetres.
const DEFAULT_PANEL_SIZE = { name: '', width_mm: 600, height_mm: 400, thickness_mm: 18 }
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
  if (!selectedId.value) {
    selectedProject.value = null
    layoutDrawings.value = []
    return
  }
  const [project, drawings] = await Promise.all([
    request(`/api/projects/${encodeURIComponent(selectedId.value)}`),
    request(`/api/projects/${encodeURIComponent(selectedId.value)}/layout-drawings`).catch(() => ({ items: [] })),
  ])
  selectedProject.value = project
  layoutDrawings.value = drawings?.items ?? []
}

async function selectProject(id) {
  selectedId.value = id
  selectedProject.value = null
  layoutDrawings.value = []
  selectedObjectId.value = ''
  clearHiddenObjects()
  cancelRenameProject()
  closeAddContainerForm()
  closeChildForm()
  closeRenameForm()
  closePanelRename()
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
    if (latestSketchupSelection?.project_id === project.id) {
      latestSketchupSelection = null
    }
    if (project.id === selectedId.value) {
      await selectProject('')
      const url = new URL(window.location.href)
      if (url.searchParams.get('project') === project.id) {
        url.searchParams.delete('project')
        window.history.replaceState({}, '', url)
      }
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
  const name = size.name?.trim() || null
  return run(`add-panel:${container.id}`, async () => {
    const result = await postJson(`${containerUrl(container)}/panels`, {
      width_mm: Number(size.width_mm),
      height_mm: Number(size.height_mm),
      thickness_mm: Number(size.thickness_mm),
      name,
    })
    selectedProject.value = result.project
    expanded[container.id] = true
    size.name = ''
    const added = result.panel_container.panels.at(-1)
    const label = added?.name ? ` «${added.name}»` : ''
    notice.value = `В контейнер «${result.panel_container.name}» добавлена панель${label} ` +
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
const layoutDrawings = ref([])
const drawingsCollapsed = ref(false)
const expanded = reactive({})
const panelExpanded = reactive({})
const openDrillingHoles = reactive({})
const openCutoutShapes = reactive({})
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
// The panel whose inline rename form is open.
const renamingPanelId = ref('')
const panelRenameDraft = ref('')

function toggleContainers() {
  containersCollapsed.value = !containersCollapsed.value
  localStorage.setItem(CONTAINERS_COLLAPSED_KEY, containersCollapsed.value ? '1' : '0')
}

async function openAddContainerForm() {
  closeChildForm()
  closeRenameForm()
  closePanelRename()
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
const togglePanel = (id, tab = 'drillings') => {
  panelExpanded[id] = panelExpanded[id] === tab ? '' : tab
}
const drillingsForPanel = (panelId) =>
  (selectedProject.value?.drillings ?? []).filter((item) => item.panel_id === panelId)
const cutoutsForPanel = (panelId) =>
  (selectedProject.value?.cutouts ?? []).filter((item) => item.panel_id === panelId)
function openChildForm(id) {
  closeAddContainerForm()
  closeRenameForm()
  closePanelRename()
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
  closePanelRename()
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
async function openPanelRename(panel) {
  closeAddContainerForm()
  closeChildForm()
  closeRenameForm()
  if (renamingPanelId.value === panel.id) {
    closePanelRename()
    return
  }
  renamingPanelId.value = panel.id
  panelRenameDraft.value = panel.name ?? ''
  await nextTick()
  const input = document.querySelector('[data-panel-rename-input]')
  input?.focus()
  input?.select()
}
function closePanelRename() {
  renamingPanelId.value = ''
  panelRenameDraft.value = ''
}

function renamePanel(container, panel) {
  const name = panelRenameDraft.value.trim()
  if (!name) return
  if (name === panel.name) {
    closePanelRename()
    return
  }

  return runPanelAction(panel.id, async () => {
    const project = await postJson(
      `${containerUrl(container)}/panels/${encodeURIComponent(panel.id)}/save-properties`,
      { name },
    )
    applyProjectUpdate(project, panel.id, panel.id)
    closePanelRename()
    notice.value = `Панель переименована в «${name}»`
  })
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
  { number: 1, code: 'Ш1', label: 'Торец Ш1 (-Y)', kind: 'edge', edge_mm: null, is_base: true },
  { number: 2, code: 'Ш2', label: 'Торец Ш2 (+Y)', kind: 'edge', edge_mm: null, is_base: false },
  { number: 3, code: 'В1', label: 'Торец В1 (-X)', kind: 'edge', edge_mm: null, is_base: true },
  { number: 4, code: 'В2', label: 'Торец В2 (+X)', kind: 'edge', edge_mm: null, is_base: false },
  { number: 5, code: 'Верх', label: 'Верхняя пласть (+Z)', kind: 'face', edge_mm: null, is_base: false },
  { number: 6, code: 'Низ', label: 'Нижняя пласть (-Z)', kind: 'face', edge_mm: null, is_base: true },
]

const panelFaces = (panel) => (panel?.faces?.length === 6 ? panel.faces : DEFAULT_PANEL_FACES)
const panelEdgeFaces = (panel) => panelFaces(panel).filter((face) => face.kind === 'edge')
const panelFaceEdge = (panel, faceNumber) =>
  panelFaces(panel).find((face) => face.number === faceNumber)?.edge_mm ?? null
const panelBaseFaces = (panel) => {
  const list = panelFaces(panel)
  const byNum = (n) => !!list.find((f) => f.number === n)?.is_base
  return {
    w: byNum(4) && !byNum(3) ? 4 : 3,
    h: byNum(2) && !byNum(1) ? 2 : 1,
    t: byNum(5) && !byNum(6) ? 5 : 6,
  }
}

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
  const faceMatch = /^(.+):face:([1-6])$/.exec(objectId)
  if (faceMatch) return faceMatch[1] === panelId
  const holeMatch = /^(.+):hole:(\d+)$/.exec(objectId)
  const drillingId = holeMatch ? holeMatch[1] : objectId
  const drilling = project?.drillings?.find((item) => item.id === drillingId)
  if (drilling && drilling.panel_id === panelId) {
    if (holeMatch) {
      const holeIndex = Number(holeMatch[2])
      return holeIndex >= 0 && holeIndex < (drilling.holes?.length ?? 0)
    }
    return true
  }
  const shapeMatch = /^(.+):shape:(\d+)$/.exec(objectId)
  const cutoutId = shapeMatch ? shapeMatch[1] : objectId
  const cutout = project?.cutouts?.find((item) => item.id === cutoutId)
  if (!cutout || cutout.panel_id !== panelId) return false
  if (shapeMatch) {
    const shapeIndex = Number(shapeMatch[2])
    return shapeIndex >= 0 && shapeIndex < (cutout.shapes?.length ?? 0)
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

function setPanelBaseFace(container, panel, faceNumber) {
  return runPanelAction(panel.id, async () => {
    const project = await postJson(
      `${containerUrl(container)}/panels/${encodeURIComponent(panel.id)}/faces`,
      { base_faces: [faceNumber] },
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
    panelExpanded[panel.id] = 'drillings'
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

async function createCutout(panel, payload) {
  let succeeded = false
  await runPanelAction(panel.id, async () => {
    const result = await postJson(`${projectUrl()}/cutouts`, payload)
    applyProjectUpdate(result.project, panel.id, panel.id)
    panelExpanded[panel.id] = 'cutouts'
    succeeded = true
  })
  return succeeded
}

async function updateCutout(cutout, payload) {
  let succeeded = false
  await runPanelAction(cutout.panel_id, async () => {
    const project = await request(
      `${projectUrl()}/cutouts/${encodeURIComponent(cutout.id)}`,
      {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify(payload),
      },
    )
    applyProjectUpdate(project, cutout.id, cutout.panel_id)
    succeeded = true
  })
  return succeeded
}

function applyCutout(cutout, applied) {
  return runPanelAction(cutout.panel_id, async () => {
    const project = await postJson(
      `${projectUrl()}/cutouts/${encodeURIComponent(cutout.id)}/apply`,
      { applied },
    )
    applyProjectUpdate(project, cutout.id, cutout.panel_id)
  })
}

function applyPanelCutouts(panel, applied) {
  return runPanelAction(panel.id, async () => {
    const project = await postJson(
      `${projectUrl()}/panels/${encodeURIComponent(panel.id)}/cutouts/apply`,
      { applied },
    )
    applyProjectUpdate(project, panel.id, panel.id)
  })
}

function deleteCutout(cutout) {
  return runPanelAction(cutout.panel_id, async () => {
    const project = await request(
      `${projectUrl()}/cutouts/${encodeURIComponent(cutout.id)}`,
      { method: 'DELETE' },
    )
    applyProjectUpdate(project, cutout.panel_id, cutout.panel_id)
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
    if (removedIds.has(renamingPanelId.value)) closePanelRename()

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

const formatBytes = (bytes) => {
  if (!Number.isFinite(bytes) || bytes < 1024) return `${bytes ?? 0} Б`
  if (bytes < 1024 * 1024) return `${Math.round(bytes / 1024)} КБ`
  return `${(bytes / (1024 * 1024)).toFixed(1).replace('.', ',')} МБ`
}

const formatPages = (count) => plural(count, 'лист', 'листа', 'листов')

// Cutting workshop parameters sent to LayOut report generation (persisted in localStorage).
const CUTTING_OPTIONS_KEY = 'sketchupLink.cuttingOptions'
const SHEET_PRESETS = [
  { label: '2800×2070', title: 'ЛДСП Egger (2800 × 2070 мм)', length: 2800, width: 2070 },
  { label: '2750×1830', title: 'ЛДСП Кроношпан / Свеза (2750 × 1830 мм)', length: 2750, width: 1830 },
  { label: '2440×1220', title: 'Фанера / МДФ (2440 × 1220 мм)', length: 2440, width: 1220 },
  { label: '1525×1525', title: 'Фанера ФК (1525 × 1525 мм)', length: 1525, width: 1525 },
]
const DEFAULT_CUTTING_OPTIONS = {
  sheet_length_mm: 2800,
  sheet_width_mm: 2070,
  kerf_mm: 4,
  trim_mm: 10,
}

function loadCuttingOptions() {
  try {
    const raw = localStorage.getItem(CUTTING_OPTIONS_KEY)
    if (!raw) return { ...DEFAULT_CUTTING_OPTIONS }
    const parsed = JSON.parse(raw)
    const length = Number(parsed?.sheet_length_mm)
    const width = Number(parsed?.sheet_width_mm)
    const kerf = Number(parsed?.kerf_mm)
    const trim = Number(parsed?.trim_mm)
    return {
      sheet_length_mm: Number.isFinite(length) && length >= 300 && length <= 10000 ? length : DEFAULT_CUTTING_OPTIONS.sheet_length_mm,
      sheet_width_mm: Number.isFinite(width) && width >= 300 && width <= 10000 ? width : DEFAULT_CUTTING_OPTIONS.sheet_width_mm,
      kerf_mm: Number.isFinite(kerf) && kerf >= 0 && kerf <= 50 ? kerf : DEFAULT_CUTTING_OPTIONS.kerf_mm,
      trim_mm: Number.isFinite(trim) && trim >= 0 && trim <= 200 ? trim : DEFAULT_CUTTING_OPTIONS.trim_mm,
    }
  } catch {
    return { ...DEFAULT_CUTTING_OPTIONS }
  }
}

const cuttingOptions = reactive(loadCuttingOptions())
const isValidCuttingOptions = computed(() => {
  const length = Number(cuttingOptions.sheet_length_mm)
  const width = Number(cuttingOptions.sheet_width_mm)
  const kerf = Number(cuttingOptions.kerf_mm)
  const trim = Number(cuttingOptions.trim_mm)
  return (
    Number.isFinite(length) && length >= 300 && length <= 10000 &&
    Number.isFinite(width) && width >= 300 && width <= 10000 &&
    Number.isFinite(kerf) && kerf >= 0 && kerf <= 50 &&
    Number.isFinite(trim) && trim >= 0 && trim <= 200 &&
    length - 2 * trim >= 100 &&
    width - 2 * trim >= 100
  )
})
watch(
  cuttingOptions,
  () => {
    if (isValidCuttingOptions.value) {
      localStorage.setItem(CUTTING_OPTIONS_KEY, JSON.stringify({
        sheet_length_mm: Number(cuttingOptions.sheet_length_mm),
        sheet_width_mm: Number(cuttingOptions.sheet_width_mm),
        kerf_mm: Number(cuttingOptions.kerf_mm),
        trim_mm: Number(cuttingOptions.trim_mm),
      }))
    }
  },
  { deep: true },
)

function applySheetPreset(preset) {
  cuttingOptions.sheet_length_mm = preset.length
  cuttingOptions.sheet_width_mm = preset.width
}

const isActiveSheetPreset = (preset) =>
  Math.abs(Number(cuttingOptions.sheet_length_mm) - preset.length) < 0.01 &&
  Math.abs(Number(cuttingOptions.sheet_width_mm) - preset.width) < 0.01

const downloadLayoutDrawingUrl = (drawing) =>
  `${projectUrl()}/layout-drawings/${encodeURIComponent(drawing.id)}/download`

async function refreshLayoutDrawings() {
  if (!selectedId.value) {
    layoutDrawings.value = []
    return
  }
  const result = await request(`${projectUrl()}/layout-drawings`)
  layoutDrawings.value = result.items ?? []
}

function generateLayoutDrawing(container = null) {
  if (!isValidCuttingOptions.value) {
    error.value = 'Проверьте параметры раскроя: лист 300–10000 мм, пропил 0–50 мм, опиловка 0–200 мм.'
    return
  }
  const actionKey = container ? `layout:${container.id}` : 'layout'
  return run(actionKey, async () => {
    const result = await postJson(`${projectUrl()}/layout-drawings`, {
      container_id: container?.id ?? null,
      open_in_layout: true,
      sheet_length_mm: Number(cuttingOptions.sheet_length_mm),
      sheet_width_mm: Number(cuttingOptions.sheet_width_mm),
      kerf_mm: Number(cuttingOptions.kerf_mm),
      trim_mm: Number(cuttingOptions.trim_mm),
    })
    await refreshLayoutDrawings()
    drawingsCollapsed.value = false
    const d = result.drawing
    const viewNote = result.has_3d_view ? 'с 3D-видом' : 'без 3D-вида (проект не загружен в SU)'
    const openNote = result.opened_in_layout ? ' и открыт в LayOut.' : '.'
    notice.value =
      `Чертёж «${d.name}» сохранён в PostgreSQL (${formatPages(d.page_count)}, ` +
      `${d.unique_panel_count} уник. из ${formatPanels(d.total_panel_count)}, ${viewNote})${openNote}`
  })
}

function openLayoutDrawing(drawing) {
  return run(`open-layout:${drawing.id}`, async () => {
    const result = await postJson(
      `${projectUrl()}/layout-drawings/${encodeURIComponent(drawing.id)}/open`,
      {},
    )
    notice.value = result.launched
      ? `Чертёж «${drawing.name}» открыт в LayOut (${result.file_path}).`
      : `Файл чертежа выгружен в ${result.file_path}, но LayOut не удалось запустить автоматически.`
  })
}

function deleteLayoutDrawing(drawing) {
  if (!window.confirm(`Удалить чертёж «${drawing.name}» из PostgreSQL?`)) {
    return
  }
  return run(`delete-layout:${drawing.id}`, async () => {
    await request(`${projectUrl()}/layout-drawings/${encodeURIComponent(drawing.id)}`, {
      method: 'DELETE',
    })
    await refreshLayoutDrawings()
    notice.value = `Чертёж «${drawing.name}» удалён из PostgreSQL`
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
  openCutoutShapes,
  hiddenObjects,
  togglingVisibility,
  childFormFor,
  childName,
  renameFormFor,
  renameName,
  renamingPanelId,
  panelRenameDraft,
  panelSize,
  isValidSize,
  edgeThicknessMm,
  isValidEdgeThickness,
  toggle,
  togglePanel,
  drillingsForPanel,
  cutoutsForPanel,
  openChildForm,
  closeChildForm,
  openRenameForm,
  closeRenameForm,
  openPanelRename,
  closePanelRename,
  select: selectInSketchup,
  toggleVisibility: toggleVisibilityInSketchup,
  addPanel,
  renamePanel,
  addContainer,
  renameContainer,
  deleteContainer,
  copy: copyContainer,
  generateLayoutDrawing,
  panelFaces,
  panelEdgeFaces,
  panelFaceEdge,
  panelBaseFaces,
  setPanelBaseFace,
  togglePanelFaceEdge,
  addAllPanelEdges,
  clearPanelEdges,
  rotatePanel,
  createDrilling,
  updateDrilling,
  applyDrilling,
  applyPanelDrillings,
  deleteDrilling,
  createCutout,
  updateCutout,
  applyCutout,
  applyPanelCutouts,
  deleteCutout,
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

  if (selecting.value && objectId !== selecting.value) {
    return
  }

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

  const faceMatch = /^(.+):face:([1-6])$/.exec(objectId)
  const holeMatch = /^(.+):hole:(\d+)$/.exec(objectId)
  const shapeMatch = /^(.+):shape:(\d+)$/.exec(objectId)
  const targetDrillingId = holeMatch ? holeMatch[1] : objectId
  const targetCutoutId = shapeMatch ? shapeMatch[1] : objectId
  const drillingMatch = faceMatch || shapeMatch
    ? null
    : selectedProject.value?.drillings?.find((item) => item.id === targetDrillingId)
  const cutoutMatch = faceMatch || holeMatch || drillingMatch
    ? null
    : selectedProject.value?.cutouts?.find((item) => item.id === targetCutoutId)
  const lookupId = faceMatch
    ? faceMatch[1]
    : drillingMatch
      ? drillingMatch.panel_id
      : cutoutMatch
        ? cutoutMatch.panel_id
        : objectId

  let ancestors = findAncestorContainerIds(selectedProject.value?.panel_containers, lookupId)
  if (!ancestors && selectedId.value) {
    await loadSelectedProject().catch(() => null)
    const reloadedDrilling = faceMatch || shapeMatch
      ? null
      : selectedProject.value?.drillings?.find((item) => item.id === targetDrillingId)
    const reloadedCutout = faceMatch || holeMatch || reloadedDrilling
      ? null
      : selectedProject.value?.cutouts?.find((item) => item.id === targetCutoutId)
    const targetPanelId = faceMatch
      ? faceMatch[1]
      : reloadedDrilling
        ? reloadedDrilling.panel_id
        : reloadedCutout
          ? reloadedCutout.panel_id
          : objectId
    ancestors = findAncestorContainerIds(selectedProject.value?.panel_containers, targetPanelId)
    if (reloadedDrilling) {
      panelExpanded[reloadedDrilling.panel_id] = 'drillings'
      if (holeMatch) openDrillingHoles[reloadedDrilling.id] = true
    } else if (reloadedCutout) {
      panelExpanded[reloadedCutout.panel_id] = 'cutouts'
      if (shapeMatch) openCutoutShapes[reloadedCutout.id] = true
    }
  } else if (drillingMatch) {
    panelExpanded[drillingMatch.panel_id] = 'drillings'
    if (holeMatch) openDrillingHoles[drillingMatch.id] = true
  } else if (cutoutMatch) {
    panelExpanded[cutoutMatch.panel_id] = 'cutouts'
    if (shapeMatch) openCutoutShapes[cutoutMatch.id] = true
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
  const domId = faceMatch ? faceMatch[1] : objectId
  const element = document.querySelector(`[data-object-id="${CSS.escape(domId)}"]`)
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
        <div class="current-header-actions">
          <button
            class="button button-primary button-with-icon"
            type="button"
            :disabled="!!busy || selectedSummary.panel_count === 0 || !isValidCuttingOptions"
            title="Сгенерировать чертёж мебели в LayOut (спецификация + ведомость закупки + карты раскроя + карты присадки), сохранить в PostgreSQL и открыть"
            @click="generateLayoutDrawing()"
          >
            <svg viewBox="0 0 16 16" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.6" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">
              <rect x="2" y="2.5" width="12" height="11" rx="1.5" />
              <path d="M2 6h12" />
              <path d="M6.5 6v7.5" />
            </svg>
            <span>{{ busy === 'layout' ? 'Генерация LayOut…' : 'Чертёж в LayOut' }}</span>
          </button>
          <button
            class="button button-secondary"
            :disabled="!!busy"
            title="Выберите в SketchUp контейнер или объект внутри него; сохраняется внешний контейнер со всем содержимым"
            @click="saveSelectedContainer"
          >
            {{ busy === 'save' ? 'Сохранение…' : 'Сохранить выбранный в SU контейнер' }}
          </button>
        </div>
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

      <div class="drawings-section">
        <div class="section-bar">
          <button
            class="collapse-toggle"
            type="button"
            :aria-expanded="!drawingsCollapsed"
            aria-controls="layout-drawings-list"
            @click="drawingsCollapsed = !drawingsCollapsed"
          >
            <span class="chevron" :class="{ open: !drawingsCollapsed }" aria-hidden="true">▸</span>
            Чертежи LayOut (PostgreSQL)
            <span class="count-badge">{{ layoutDrawings.length }}</span>
          </button>
          <button
            class="button button-secondary button-small"
            type="button"
            :disabled="!!busy || selectedSummary.panel_count === 0 || !isValidCuttingOptions"
            title="Создать новый чертёж LayOut (A4, спецификация + карты раскроя + карты присадки) и сохранить в PostgreSQL"
            @click="generateLayoutDrawing()"
          >
            {{ busy === 'layout' ? 'Генерация…' : '+ Новый чертёж' }}
          </button>
        </div>

        <div class="cutting-toolbar" role="group" aria-label="Параметры раскроя листа для отчёта LayOut">
          <span class="panel-form-label">Раскрой, мм:</span>
          <div class="cutting-presets" role="group" aria-label="Стандартные форматы листа">
            <button
              v-for="preset in SHEET_PRESETS"
              :key="preset.label"
              class="edge-preset-btn cutting-preset-btn"
              :class="{ active: isActiveSheetPreset(preset) }"
              type="button"
              :title="preset.title"
              @click="applySheetPreset(preset)"
            >
              {{ preset.label }}
            </button>
          </div>
          <label class="size-field" title="Длина листа (мм)">
            <span>Лист Д</span>
            <input
              v-model.number="cuttingOptions.sheet_length_mm"
              class="text-input cutting-size-input"
              type="number"
              min="300"
              max="10000"
              step="1"
              aria-label="Длина листа, мм"
            />
          </label>
          <label class="size-field" title="Ширина листа (мм)">
            <span>Ш</span>
            <input
              v-model.number="cuttingOptions.sheet_width_mm"
              class="text-input cutting-size-input"
              type="number"
              min="300"
              max="10000"
              step="1"
              aria-label="Ширина листа, мм"
            />
          </label>
          <label class="size-field" title="Ширина пропила пилы (керф), мм">
            <span>Пропил</span>
            <input
              v-model.number="cuttingOptions.kerf_mm"
              class="text-input cutting-small-input"
              type="number"
              min="0"
              max="50"
              step="0.5"
              aria-label="Ширина пропила, мм"
            />
          </label>
          <label class="size-field" title="Опиловка (торцовка) краёв листа по периметру, мм">
            <span>Опиловка</span>
            <input
              v-model.number="cuttingOptions.trim_mm"
              class="text-input cutting-small-input"
              type="number"
              min="0"
              max="200"
              step="1"
              aria-label="Опиловка краёв листа, мм"
            />
          </label>
          <span v-if="!isValidCuttingOptions" class="cutting-error-hint">Неверные размеры листа / опиловки</span>
        </div>

        <div v-show="!drawingsCollapsed" id="layout-drawings-list" class="repository">
          <p v-if="layoutDrawings.length === 0" class="empty-state">
            Чертежей LayOut пока нет. Нажмите «Чертёж в LayOut», чтобы сгенерировать спецификацию и карты присадки и сохранить файл в PostgreSQL.
          </p>
          <ul v-else class="group-list">
            <li v-for="drawing in layoutDrawings" :key="drawing.id" class="group-card drawing-card">
              <div class="group-info">
                <div class="drawing-title-row">
                  <span class="drawing-title">{{ drawing.name }}</span>
                  <span class="drawing-format-badge">A4</span>
                </div>
                <span class="drawing-meta">
                  {{ formatPages(drawing.page_count) }} ·
                  {{ drawing.unique_panel_count }} уник. / {{ formatPanels(drawing.total_panel_count) }} ·
                  {{ drawing.total_hole_count }} отв. ·
                  {{ formatBytes(drawing.size_bytes) }} ·
                  {{ formatDate(drawing.created_at) }}
                </span>
              </div>
              <div class="drawing-actions">
                <button
                  class="button button-primary button-small"
                  type="button"
                  :disabled="!!busy"
                  title="Извлечь чертёж из PostgreSQL и открыть в SketchUp LayOut"
                  @click="openLayoutDrawing(drawing)"
                >
                  {{ busy === `open-layout:${drawing.id}` ? 'Открытие…' : 'Открыть в LayOut' }}
                </button>
                <a
                  class="button button-secondary button-small drawing-download-link"
                  :href="downloadLayoutDrawingUrl(drawing)"
                  :download="drawing.file_name"
                  title="Скачать .layout файл из PostgreSQL"
                >
                  Скачать
                </a>
                <button
                  class="icon-button delete-button"
                  type="button"
                  :disabled="!!busy"
                  title="Удалить чертёж из PostgreSQL"
                  :aria-label="`Удалить чертёж ${drawing.name}`"
                  @click="deleteLayoutDrawing(drawing)"
                >
                  <svg viewBox="0 0 16 16" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" aria-hidden="true">
                    <path d="M3 8h10" />
                  </svg>
                </button>
              </div>
            </li>
          </ul>
        </div>
      </div>
    </section>
  </main>

  <div v-if="notice || error" class="message-dock">
    <div v-if="notice" class="message message-success" role="status">
      <span class="message-text">{{ notice }}</span>
      <button class="message-close" type="button" aria-label="Скрыть уведомление" @click="notice = ''">×</button>
    </div>
    <div v-if="error" class="message message-error" role="alert">
      <span class="message-text">{{ error }}</span>
      <button class="message-close" type="button" aria-label="Скрыть ошибку" @click="error = ''">×</button>
    </div>
  </div>

  <footer class="status-bar" :class="`sync-${syncState}`" aria-live="polite">
    <span class="sync-dot" aria-hidden="true"></span>
    <span class="status-text">{{ syncMessage || 'Ожидание изменений в SketchUp' }}</span>
    <span v-if="lastSaved" class="status-time">последнее сохранение {{ lastSaved }}</span>
  </footer>
</template>
