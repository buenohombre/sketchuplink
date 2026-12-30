<script setup>
import { computed, inject, reactive, ref, watch } from 'vue'

const props = defineProps({
  container: { type: Object, required: true },
  panel: { type: Object, required: true },
})

const tree = inject('containerTree')

const faces = computed(() => tree.panelFaces(props.panel))
const baseFaces = computed(() => tree.panelBaseFaces(props.panel))
const baseEdgeFaces = computed(() =>
  [baseFaces.value.w, baseFaces.value.h]
    .map((num) => faces.value.find((f) => f.number === num))
    .filter(Boolean),
)
const isBaseFaceNumber = (faceNumber) =>
  faceNumber === baseFaces.value.w ||
  faceNumber === baseFaces.value.h ||
  faceNumber === baseFaces.value.t

const BASE_PAIRS = [
  { key: 'w', label: 'Ш (U)', faces: [3, 4] },
  { key: 'h', label: 'В (V)', faces: [1, 2] },
  { key: 't', label: 'Т', faces: [6, 5] },
]

const PRESETS = [
  { id: 'rastex15_cam', label: 'Hettich Rastex 15 — чашка Ø15×13 (пласть)', faceKind: 'face', dia: 15, depth: 13 },
  { id: 'rastex15_edge', label: 'Hettich Rastex 15 — ввод штока Ø8×34 (торец)', faceKind: 'edge', dia: 8, depth: 34 },
  { id: 'rastex15_bolt', label: 'Hettich Rastex 15 — шток Ø5×11,5 (пласть)', faceKind: 'face', dia: 5, depth: 11.5 },
  { id: 'master32_rastex_dowel_edge', label: 'Мастер 32: Rastex 15 + Шкант (торец)', faceKind: 'edge', dia: 8, depth: 34 },
  { id: 'master32_rastex_dowel_face', label: 'Мастер 32: Шток Rastex 15 + Шкант (пласть)', faceKind: 'face', dia: 5, depth: 11.5 },
  { id: 'dowel_edge', label: 'Шкант Ø8×22 (торец)', faceKind: 'edge', dia: 8, depth: 22 },
  { id: 'dowel_face', label: 'Шкант Ø8×12 (пласть)', faceKind: 'face', dia: 8, depth: 12 },
  { id: 'master32_row', label: 'Мастер 32: ряд с шагом 32 мм', faceKind: 'any', dia: 5, depth: 12 },
  { id: 'custom', label: 'Произвольная (ручные координаты)', faceKind: 'any', dia: 8, depth: 12 },
]

const LAYOUT_MODES = [
  { id: 'symmetric_ends', label: 'От обоих краёв (Т-линейка)' },
  { id: 'symmetric_with_middle', label: 'Края + центр (кратно 32)' },
  { id: 'row_step32', label: 'Ряд с шагом 32 мм' },
  { id: 'from_start', label: 'От начала линии (кол-во)' },
]

const drillings = computed(() => tree.drillingsForPanel(props.panel.id))
const appliedCount = computed(() => drillings.value.filter((d) => d.applied).length)
const anyUnapplied = computed(() => drillings.value.some((d) => !d.applied))
const anyApplied = computed(() => appliedCount.value > 0)
const isBusy = computed(() => !!tree.busy || !!tree.panelBusy[props.panel.id])

const showAddForm = ref(false)
const editingDrillingId = ref('')
const isEditing = computed(() => editingDrillingId.value !== '')
const editingDrilling = computed(() =>
  editingDrillingId.value ? drillings.value.find((d) => d.id === editingDrillingId.value) ?? null : null,
)
let suppressFormWatchers = false

const openHoles = tree.openDrillingHoles
const holeSelectionId = (drilling, hIdx) => `${drilling.id}:hole:${hIdx}`
const addingHoleFor = ref('')
const editingHoleKey = ref('')
const editHoleDraft = reactive({ u_mm: 37, v_mm: 9, diameter_mm: 8, depth_mm: 12, kind: 'custom' })
const newHoleDraft = reactive({ u_mm: 37, v_mm: 9, diameter_mm: 8, depth_mm: 12, kind: 'custom' })

const HOLE_KINDS = [
  { id: 'rastex_cam', label: 'Rastex чашка' },
  { id: 'rastex_edge', label: 'Rastex ввод' },
  { id: 'rastex_bolt', label: 'Rastex шток' },
  { id: 'dowel', label: 'Шкант' },
  { id: 'system32', label: 'Мастер 32' },
  { id: 'custom', label: 'Отверстие' },
]

const form = reactive({
  preset: 'master32_rastex_dowel_edge',
  face_number: 3,
  name: '',
  reference_edge: tree.panelBaseFaces(props.panel).w,
  edge_offset_mm: 34,
  thickness_offset_mm: Number((props.panel.thickness_mm / 2).toFixed(2)),
  start_offset_mm: 37,
  end_offset_mm: 37,
  step_mm: 32,
  layout_mode: 'symmetric_ends',
  count: 3,
  rastex_first: true,
  diameter_mm: 8,
  depth_mm: 34,
  dowel_diameter_mm: 8,
  dowel_depth_mm: 22,
  create_paired_edge_drilling: true,
  apply_immediately: false,
  custom_line: { start_u_mm: 0, start_v_mm: 34, end_u_mm: 300, end_v_mm: 34 },
  custom_holes: [{ u_mm: 37, v_mm: 34, diameter_mm: 15, depth_mm: 13, kind: 'custom' }],
})

const currentPreset = computed(() => PRESETS.find((p) => p.id === form.preset) ?? PRESETS[0])
const isEdgeFace = computed(() => form.face_number >= 1 && form.face_number <= 4)
const isFlatFace = computed(() => form.face_number === 5 || form.face_number === 6)
const isPairPreset = computed(() =>
  form.preset === 'master32_rastex_dowel_edge' || form.preset === 'master32_rastex_dowel_face',
)

function faceDims(faceNumber) {
  const w = Number(props.panel.width_mm)
  const h = Number(props.panel.height_mm)
  const t = Number(props.panel.thickness_mm)
  if (faceNumber === 1 || faceNumber === 2) return { uMax: w, vMax: t, maxDepth: h }
  if (faceNumber === 3 || faceNumber === 4) return { uMax: h, vMax: t, maxDepth: w }
  return { uMax: w, vMax: h, maxDepth: t }
}

function faceLabel(faceNumber) {
  const found = faces.value.find((f) => f.number === faceNumber)
  return found ? `Грань ${found.number} · ${found.code}` : `Грань ${faceNumber}`
}

function refEdgeShortLabel(faceNumber) {
  const found = faces.value.find((f) => f.number === faceNumber)
  return found ? `${found.number} · ${found.code}` : `${faceNumber}`
}

function refEdgeTitle(drilling) {
  const found = faces.value.find((f) => f.number === drilling.reference_edge)
  const edgeText = found ? `${found.number}: ${found.label}` : `Грань ${drilling.reference_edge}`
  const offsetText = drilling.edge_offset_mm != null
    ? `, отступ линии ${tree.formatNumber(drilling.edge_offset_mm)} мм`
    : ''
  return `Базовая грань отсчёта: ${edgeText}${offsetText}`
}

function faceAxisHint(faceNumber) {
  const b = baseFaces.value
  const code = (n) => {
    const f = faces.value.find((item) => item.number === n)
    return f ? `${f.number}·${f.code}` : `${n}`
  }
  const opp = (n) => ({ 1: 2, 2: 1, 3: 4, 4: 3, 5: 6, 6: 5 })[n] ?? n
  if (faceNumber === 1 || faceNumber === 2) {
    return {
      u: `U вдоль ширины (от ${code(b.w)} к ${code(opp(b.w))}), мм`,
      v: `V по толщине (от ${code(b.t)} к ${code(opp(b.t))}), мм`,
      uBase: code(b.w),
      vBase: code(b.t),
    }
  }
  if (faceNumber === 3 || faceNumber === 4) {
    return {
      u: `U вдоль высоты (от ${code(b.h)} к ${code(opp(b.h))}), мм`,
      v: `V по толщине (от ${code(b.t)} к ${code(opp(b.t))}), мм`,
      uBase: code(b.h),
      vBase: code(b.t),
    }
  }
  return {
    u: `U по ширине (от ${code(b.w)} к ${code(opp(b.w))}), мм`,
    v: `V по высоте (от ${code(b.h)} к ${code(opp(b.h))}), мм`,
    uBase: code(b.w),
    vBase: code(b.h),
  }
}

watch(
  baseFaces,
  (b) => {
    if (suppressFormWatchers) return
    if (form.reference_edge === 1 || form.reference_edge === 2) {
      form.reference_edge = b.h
    } else {
      form.reference_edge = b.w
    }
  },
)

const pairedEdgeTargetNumber = computed(() => {
  const b = baseFaces.value
  const dims = faceDims(form.face_number)
  const off = Number(form.edge_offset_mm) || 34
  const opp = (n) => ({ 1: 2, 2: 1, 3: 4, 4: 3 })[n] ?? n
  if (form.reference_edge === b.h) {
    return off <= dims.vMax / 2 ? b.h : opp(b.h)
  }
  return off <= dims.uMax / 2 ? b.w : opp(b.w)
})

function isFaceAllowed(face) {
  const kind = currentPreset.value.faceKind
  return kind === 'any' || kind === face.kind
}

function roundMm(value) {
  return Number(Number(value).toFixed(3))
}

function buildGeometryForPreset(presetId) {
  const dims = faceDims(form.face_number)
  if (presetId === 'custom') {
    return {
      ...dims,
      line: {
        start_u_mm: roundMm(form.custom_line.start_u_mm),
        start_v_mm: roundMm(form.custom_line.start_v_mm),
        end_u_mm: roundMm(form.custom_line.end_u_mm),
        end_v_mm: roundMm(form.custom_line.end_v_mm),
      },
      holes: form.custom_holes.map((h) => ({
        u_mm: roundMm(h.u_mm),
        v_mm: roundMm(h.v_mm),
        diameter_mm: roundMm(h.diameter_mm),
        depth_mm: roundMm(h.depth_mm),
        kind: h.kind || 'custom',
      })),
    }
  }

  let span = dims.uMax
  let line = { start_u_mm: 0, start_v_mm: roundMm(dims.vMax / 2), end_u_mm: roundMm(dims.uMax), end_v_mm: roundMm(dims.vMax / 2) }
  let pointAt = (s) => ({ u: roundMm(s), v: roundMm(form.thickness_offset_mm) })

  if (isEdgeFace.value) {
    const vc = roundMm(Number(form.thickness_offset_mm) || dims.vMax / 2)
    span = dims.uMax
    line = { start_u_mm: 0, start_v_mm: vc, end_u_mm: roundMm(dims.uMax), end_v_mm: vc }
    pointAt = (s) => ({ u: roundMm(s), v: vc })
  } else {
    const off = roundMm(Number(form.edge_offset_mm) || 34)
    if (form.reference_edge === baseFaces.value.h) {
      span = dims.uMax
      line = { start_u_mm: 0, start_v_mm: off, end_u_mm: roundMm(dims.uMax), end_v_mm: off }
      pointAt = (s) => ({ u: roundMm(s), v: off })
    } else {
      span = dims.vMax
      line = { start_u_mm: off, start_v_mm: 0, end_u_mm: off, end_v_mm: roundMm(dims.vMax) }
      pointAt = (s) => ({ u: off, v: roundMm(s) })
    }
  }

  const startOff = Math.max(0, Number(form.start_offset_mm) || 0)
  const endOff = Math.max(0, Number(form.end_offset_mm) || 0)
  const step = Math.max(1, Number(form.step_mm) || 32)
  const holes = []
  const isPair = presetId === 'master32_rastex_dowel_edge' || presetId === 'master32_rastex_dowel_face'

  if (isPair) {
    const rDia = roundMm(Number(form.diameter_mm) || (presetId === 'master32_rastex_dowel_edge' ? 8 : 5))
    const rDepth = roundMm(Math.min(Number(form.depth_mm) || (presetId === 'master32_rastex_dowel_edge' ? 34 : 11.5), dims.maxDepth))
    const dDia = roundMm(Number(form.dowel_diameter_mm) || 8)
    const dDepth = roundMm(Math.min(Number(form.dowel_depth_mm) || (presetId === 'master32_rastex_dowel_edge' ? 22 : 12), dims.maxDepth))
    const rKind = presetId === 'master32_rastex_dowel_edge' ? 'rastex_edge' : 'rastex_bolt'

    const entries = []
    const s1 = startOff
    const s2 = startOff + step
    const e1 = span - endOff
    const e2 = e1 - step
    const addPair = (outer, inner) => {
      if (form.rastex_first) {
        entries.push({ s: outer, diameter_mm: rDia, depth_mm: rDepth, kind: rKind })
        entries.push({ s: inner, diameter_mm: dDia, depth_mm: dDepth, kind: 'dowel' })
      } else {
        entries.push({ s: outer, diameter_mm: dDia, depth_mm: dDepth, kind: 'dowel' })
        entries.push({ s: inner, diameter_mm: rDia, depth_mm: rDepth, kind: rKind })
      }
    }
    if (s2 + 16 <= e2) {
      addPair(s1, s2)
      addPair(e1, e2)
    } else if (s1 + step <= e1) {
      addPair(s1, s2)
    } else {
      entries.push({ s: span / 2, diameter_mm: rDia, depth_mm: rDepth, kind: rKind })
    }
    entries.sort((a, b) => a.s - b.s)
    for (const item of entries) {
      const pt = pointAt(item.s)
      holes.push({ u_mm: pt.u, v_mm: pt.v, diameter_mm: item.diameter_mm, depth_mm: item.depth_mm, kind: item.kind })
    }
  } else {
    const positions = []
    const usableEnd = span - endOff
    if (form.layout_mode === 'row_step32') {
      for (let s = startOff; s <= usableEnd + 0.01 && positions.length < 100; s += step) {
        positions.push(s)
      }
    } else if (form.layout_mode === 'from_start') {
      const n = Math.max(1, Math.min(50, Number(form.count) || 2))
      for (let i = 0; i < n; i++) positions.push(startOff + i * step)
    } else if (form.layout_mode === 'symmetric_with_middle') {
      if (usableEnd > startOff + 1) {
        positions.push(startOff)
        const mid = (startOff + usableEnd) / 2
        const snapped = startOff + Math.round((mid - startOff) / step) * step
        if (snapped > startOff + step * 0.5 && snapped < usableEnd - step * 0.5) positions.push(snapped)
        positions.push(usableEnd)
      } else {
        positions.push(span / 2)
      }
    } else {
      if (usableEnd > startOff + 1) {
        positions.push(startOff, usableEnd)
      } else {
        positions.push(span / 2)
      }
    }
    if (positions.length === 0) positions.push(span / 2)

    const dia = roundMm(Number(form.diameter_mm) || 8)
    const depth = roundMm(Math.min(Number(form.depth_mm) || 12, dims.maxDepth))
    const kind =
      presetId === 'rastex15_cam'
        ? 'rastex_cam'
        : presetId === 'rastex15_edge'
          ? 'rastex_edge'
          : presetId === 'rastex15_bolt'
            ? 'rastex_bolt'
            : presetId.startsWith('dowel')
              ? 'dowel'
              : presetId === 'master32_row'
                ? 'system32'
                : 'custom'
    for (const s of positions) {
      const pt = pointAt(s)
      holes.push({ u_mm: pt.u, v_mm: pt.v, diameter_mm: dia, depth_mm: depth, kind })
    }
  }

  return { ...dims, line, holes }
}

watch(
  () => form.preset,
  (presetId, oldPresetId) => {
    if (suppressFormWatchers) return
    const p = PRESETS.find((item) => item.id === presetId)
    if (!p) return
    if (p.faceKind === 'edge' && !isEdgeFace.value) form.face_number = 3
    if (p.faceKind === 'face' && !isFlatFace.value) form.face_number = 6

    if (presetId === 'custom') {
      if (oldPresetId && oldPresetId !== 'custom') {
        const prev = buildGeometryForPreset(oldPresetId)
        form.custom_line = { ...prev.line }
        form.custom_holes = prev.holes.length
          ? prev.holes.map((h) => ({ ...h }))
          : [{ u_mm: Math.min(37, Number((prev.uMax / 2).toFixed(1))), v_mm: Number((prev.vMax / 2).toFixed(1)), diameter_mm: 8, depth_mm: Math.min(12, prev.maxDepth), kind: 'custom' }]
      } else {
        const dims = faceDims(form.face_number)
        const midV = Number((dims.vMax / 2).toFixed(1))
        form.custom_line = { start_u_mm: 0, start_v_mm: midV, end_u_mm: dims.uMax, end_v_mm: midV }
        form.custom_holes = [
          { u_mm: Math.min(37, Number((dims.uMax / 2).toFixed(1))), v_mm: midV, diameter_mm: 8, depth_mm: Math.min(12, dims.maxDepth), kind: 'custom' },
        ]
      }
      return
    }

    form.diameter_mm = p.dia
    form.depth_mm = p.depth
    form.thickness_offset_mm = Number((props.panel.thickness_mm / 2).toFixed(2))
    if (presetId === 'rastex15_cam') {
      form.edge_offset_mm = 34
      form.layout_mode = 'symmetric_ends'
    } else if (presetId === 'master32_row') {
      form.edge_offset_mm = 37
      form.layout_mode = 'row_step32'
    } else if (presetId === 'rastex15_bolt' || presetId === 'dowel_face' || presetId === 'master32_rastex_dowel_face') {
      form.edge_offset_mm = Number((props.panel.thickness_mm / 2).toFixed(2))
      form.dowel_depth_mm = 12
      form.layout_mode = 'symmetric_ends'
    } else if (presetId === 'master32_rastex_dowel_edge') {
      form.dowel_depth_mm = 22
      form.layout_mode = 'symmetric_ends'
    }
  },
)

// Client-side preview of the marking line & holes for immediate visual feedback.
const previewGeometry = computed(() => buildGeometryForPreset(form.preset))

const svgBox = computed(() => {
  const g = previewGeometry.value
  const maxDim = Math.max(g.uMax, g.vMax)
  const padX = maxDim * 0.19
  const padY = maxDim * 0.14
  return {
    viewBox: `${-padX} ${-padY} ${g.uMax + padX * 2} ${g.vMax + padY * 2}`,
    strokeW: maxDim * 0.008,
    fontSize: maxDim * 0.062,
  }
})

const svgTransform = computed(() => {
  const g = previewGeometry.value
  const b = baseFaces.value
  const isWEdge = form.face_number === 1 || form.face_number === 2
  const flipU = isFlatFace.value || isWEdge ? b.w === 4 : b.h === 2
  const flipV = isFlatFace.value ? b.h === 2 : b.t === 5
  return {
    flipU,
    flipV,
    x: (u) => (flipU ? g.uMax - u : u),
    y: (v) => (flipV ? v : g.vMax - v),
  }
})

const previewRefEdgeLine = computed(() => {
  if (!isFlatFace.value || form.preset === 'custom') return null
  const g = previewGeometry.value
  if (form.reference_edge === 1) return { x1: 0, y1: g.vMax, x2: g.uMax, y2: g.vMax }
  if (form.reference_edge === 2) return { x1: 0, y1: 0, x2: g.uMax, y2: 0 }
  if (form.reference_edge === 3) return { x1: 0, y1: 0, x2: 0, y2: g.vMax }
  if (form.reference_edge === 4) return { x1: g.uMax, y1: 0, x2: g.uMax, y2: g.vMax }
  return null
})

const previewSideLabels = computed(() => {
  const g = previewGeometry.value
  const fs = svgBox.value.fontSize
  const b = baseFaces.value
  const activeRef = isFlatFace.value && form.preset !== 'custom' ? form.reference_edge : null

  if (isFlatFace.value) {
    return [
      { key: 'top', text: '2 Ш2', x: g.uMax / 2, y: -fs * 0.5, anchor: 'middle', isRef: activeRef === 2, isBase: b.h === 2 },
      { key: 'bottom', text: '1 Ш1', x: g.uMax / 2, y: g.vMax + fs * 1.15, anchor: 'middle', isRef: activeRef === 1, isBase: b.h === 1 },
      { key: 'left', text: '3 В1', x: -fs * 0.45, y: g.vMax / 2, anchor: 'end', baseline: 'central', isRef: activeRef === 3, isBase: b.w === 3 },
      { key: 'right', text: '4 В2', x: g.uMax + fs * 0.45, y: g.vMax / 2, anchor: 'start', baseline: 'central', isRef: activeRef === 4, isBase: b.w === 4 },
    ]
  }

  const isWEdge = form.face_number === 1 || form.face_number === 2
  return [
    { key: 'top', text: '5 Верх', x: g.uMax / 2, y: -fs * 0.5, anchor: 'middle', isRef: false, isBase: b.t === 5 },
    { key: 'bottom', text: '6 Низ', x: g.uMax / 2, y: g.vMax + fs * 1.15, anchor: 'middle', isRef: false, isBase: b.t === 6 },
    { key: 'left', text: isWEdge ? '3 В1' : '1 Ш1', x: -fs * 0.45, y: g.vMax / 2, anchor: 'end', baseline: 'central', isRef: false, isBase: isWEdge ? b.w === 3 : b.h === 1 },
    { key: 'right', text: isWEdge ? '4 В2' : '2 Ш2', x: g.uMax + fs * 0.45, y: g.vMax / 2, anchor: 'start', baseline: 'central', isRef: false, isBase: isWEdge ? b.w === 4 : b.h === 2 },
  ]
})

const previewAxisArrows = computed(() => {
  const g = previewGeometry.value
  const tf = svgTransform.value
  const uLen = Math.min(g.uMax * 0.24, Math.max(g.uMax, g.vMax) * 0.2)
  const vLen = isFlatFace.value
    ? Math.min(g.vMax * 0.28, Math.max(g.uMax, g.vMax) * 0.2)
    : g.vMax * 0.8
  const headU = Math.min(uLen * 0.32, svgBox.value.fontSize * 0.55)
  const headV = Math.min(vLen * 0.35, svgBox.value.fontSize * 0.55)
  const ox = tf.x(0)
  const oy = tf.y(0)
  const uDir = tf.flipU ? -1 : 1
  const vDir = tf.flipV ? 1 : -1
  const uTipX = ox + uDir * uLen
  const vTipY = oy + vDir * vLen
  return {
    uLine: { x1: ox, y1: oy, x2: uTipX - uDir * headU * 0.6, y2: oy },
    uHead: `${uTipX},${oy} ${uTipX - uDir * headU},${oy - headU * 0.45} ${uTipX - uDir * headU},${oy + headU * 0.45}`,
    uText: { x: uTipX + uDir * headU * 0.45, y: oy, anchor: uDir > 0 ? 'start' : 'end' },
    vLine: { x1: ox, y1: oy, x2: ox, y2: vTipY - vDir * headV * 0.6 },
    vHead: `${ox},${vTipY} ${ox - headV * 0.45},${vTipY - vDir * headV} ${ox + headV * 0.45},${vTipY - vDir * headV}`,
    vText: { x: ox + uDir * headV * 0.65, y: vTipY, anchor: uDir > 0 ? 'start' : 'end' },
  }
})

function addCustomHoleRow() {
  const last = form.custom_holes[form.custom_holes.length - 1]
  form.custom_holes.push(
    last
      ? { ...last, u_mm: Number((Number(last.u_mm) + 32).toFixed(1)) }
      : { u_mm: 37, v_mm: 34, diameter_mm: 8, depth_mm: 12, kind: 'custom' },
  )
}

function removeCustomHoleRow(index) {
  if (form.custom_holes.length > 1) form.custom_holes.splice(index, 1)
}

function toggleAddForm() {
  if (showAddForm.value && !isEditing.value) {
    closeForm()
    return
  }
  editingDrillingId.value = ''
  form.name = ''
  showAddForm.value = true
}

function closeForm() {
  showAddForm.value = false
  editingDrillingId.value = ''
  form.name = ''
}

const DRILLING_META_KEY = 'sketchupLink.drillingFormMeta'

function readAllDrillingMeta() {
  try {
    return JSON.parse(localStorage.getItem(DRILLING_META_KEY) || '{}') || {}
  } catch {
    return {}
  }
}

function loadDrillingFormMeta(drillingId) {
  return readAllDrillingMeta()[drillingId] ?? null
}

function saveDrillingFormMeta(drillingId) {
  if (!drillingId) return
  try {
    const all = readAllDrillingMeta()
    all[drillingId] = {
      preset: form.preset,
      layout_mode: form.layout_mode,
      start_offset_mm: Number(form.start_offset_mm) || 0,
      end_offset_mm: Number(form.end_offset_mm) || 0,
      step_mm: Number(form.step_mm) || 32,
      count: Number(form.count) || 2,
      rastex_first: Boolean(form.rastex_first),
      diameter_mm: Number(form.diameter_mm) || 8,
      depth_mm: Number(form.depth_mm) || 12,
      dowel_diameter_mm: Number(form.dowel_diameter_mm) || 8,
      dowel_depth_mm: Number(form.dowel_depth_mm) || 12,
      thickness_offset_mm: Number(form.thickness_offset_mm) || Number((props.panel.thickness_mm / 2).toFixed(2)),
      edge_offset_mm: Number(form.edge_offset_mm) || 34,
      reference_edge: Number(form.reference_edge),
    }
    localStorage.setItem(DRILLING_META_KEY, JSON.stringify(all))
  } catch {
    // Ignore storage quota errors
  }
}

function holesMatchGeometry(actualHoles, expectedHoles) {
  if (actualHoles.length !== expectedHoles.length) return false
  const sortHoles = (list) =>
    [...list].sort((a, b) => (a.u_mm !== b.u_mm ? a.u_mm - b.u_mm : a.v_mm - b.v_mm))
  const a = sortHoles(actualHoles)
  const b = sortHoles(expectedHoles)
  return a.every(
    (h, idx) =>
      Math.abs(h.u_mm - b[idx].u_mm) < 0.25 &&
      Math.abs(h.v_mm - b[idx].v_mm) < 0.25 &&
      Math.abs(h.diameter_mm - b[idx].diameter_mm) < 0.1 &&
      Math.abs(h.depth_mm - b[idx].depth_mm) < 0.1 &&
      (h.kind || 'custom') === (b[idx].kind || 'custom'),
  )
}

function startEditDrilling(drilling) {
  if (showAddForm.value && editingDrillingId.value === drilling.id) {
    closeForm()
    return
  }

  suppressFormWatchers = true
  try {
    editingDrillingId.value = drilling.id
    form.face_number = drilling.face_number
    form.name = drilling.name
    form.custom_line = {
      start_u_mm: drilling.line?.start_u_mm ?? 0,
      start_v_mm: drilling.line?.start_v_mm ?? 0,
      end_u_mm: drilling.line?.end_u_mm ?? 0,
      end_v_mm: drilling.line?.end_v_mm ?? 0,
    }
    const holes = drilling.holes || []
    form.custom_holes = (
      holes.length
        ? holes
        : [{ u_mm: 37, v_mm: 9, diameter_mm: 8, depth_mm: 12, kind: 'custom' }]
    ).map((h) => ({
      u_mm: h.u_mm,
      v_mm: h.v_mm,
      diameter_mm: h.diameter_mm,
      depth_mm: h.depth_mm,
      kind: h.kind || 'custom',
    }))

    const dims = faceDims(drilling.face_number)
    const isEdge = drilling.face_number >= 1 && drilling.face_number <= 4
    const presetInfo = PRESETS.find((p) => p.id === drilling.preset)
    const knownPreset =
      presetInfo &&
      presetInfo.id !== 'custom' &&
      (presetInfo.faceKind === 'any' || (presetInfo.faceKind === 'edge' ? isEdge : !isEdge))
        ? presetInfo.id
        : 'custom'
    const savedMeta = loadDrillingFormMeta(drilling.id)

    let resolvedPreset = 'custom'
    if (knownPreset !== 'custom' && holes.length > 0 && drilling.line) {
      const line = drilling.line
      const horiz = Math.abs(line.start_v_mm - line.end_v_mm) < 0.05
      const vert = Math.abs(line.start_u_mm - line.end_u_mm) < 0.05

      let axisOk = false
      let span = dims.uMax
      let mapped = []

      if (isEdge && horiz && holes.every((h) => Math.abs(h.v_mm - line.start_v_mm) < 0.15)) {
        axisOk = true
        form.thickness_offset_mm = Number(line.start_v_mm.toFixed(2))
        span = dims.uMax
        mapped = holes.map((h) => ({ s: h.u_mm, diameter_mm: h.diameter_mm, depth_mm: h.depth_mm, kind: h.kind || 'custom' }))
      } else if (!isEdge && horiz && holes.every((h) => Math.abs(h.v_mm - line.start_v_mm) < 0.15)) {
        axisOk = true
        form.reference_edge = baseFaces.value.h
        form.edge_offset_mm = Number(line.start_v_mm.toFixed(2))
        span = dims.uMax
        mapped = holes.map((h) => ({ s: h.u_mm, diameter_mm: h.diameter_mm, depth_mm: h.depth_mm, kind: h.kind || 'custom' }))
      } else if (!isEdge && vert && holes.every((h) => Math.abs(h.u_mm - line.start_u_mm) < 0.15)) {
        axisOk = true
        form.reference_edge = baseFaces.value.w
        form.edge_offset_mm = Number(line.start_u_mm.toFixed(2))
        span = dims.vMax
        mapped = holes.map((h) => ({ s: h.v_mm, diameter_mm: h.diameter_mm, depth_mm: h.depth_mm, kind: h.kind || 'custom' }))
      }

      if (axisOk) {
        mapped.sort((a, b) => a.s - b.s)
        const isPair = knownPreset === 'master32_rastex_dowel_edge' || knownPreset === 'master32_rastex_dowel_face'

        if (isPair) {
          const rastexHole = mapped.find((h) => h.kind === 'rastex_edge' || h.kind === 'rastex_bolt')
          const dowelHole = mapped.find((h) => h.kind === 'dowel')
          if (rastexHole) {
            form.diameter_mm = Number(rastexHole.diameter_mm.toFixed(2))
            form.depth_mm = Number(rastexHole.depth_mm.toFixed(2))
            if (dowelHole) {
              form.dowel_diameter_mm = Number(dowelHole.diameter_mm.toFixed(2))
              form.dowel_depth_mm = Number(dowelHole.depth_mm.toFixed(2))
            }
            if (mapped.length === 4) {
              form.start_offset_mm = Number(Math.max(0, mapped[0].s).toFixed(2))
              form.end_offset_mm = Number(Math.max(0, span - mapped[3].s).toFixed(2))
              form.step_mm = Number(Math.max(1, mapped[1].s - mapped[0].s).toFixed(2))
              form.rastex_first = mapped[0].kind !== 'dowel'
            } else if (mapped.length === 2) {
              form.start_offset_mm = Number(Math.max(0, mapped[0].s).toFixed(2))
              form.step_mm = Number(Math.max(1, mapped[1].s - mapped[0].s).toFixed(2))
              form.end_offset_mm = savedMeta?.end_offset_mm ?? form.start_offset_mm
              form.rastex_first = mapped[0].kind !== 'dowel'
            } else if (mapped.length === 1) {
              form.start_offset_mm = savedMeta?.start_offset_mm ?? 37
              form.end_offset_mm = savedMeta?.end_offset_mm ?? 37
              form.step_mm = savedMeta?.step_mm ?? 32
              form.rastex_first = savedMeta?.rastex_first ?? true
            }
            if (holesMatchGeometry(holes, buildGeometryForPreset(knownPreset).holes)) {
              resolvedPreset = knownPreset
            }
          }
        } else {
          const first = mapped[0]
          const last = mapped[mapped.length - 1]
          const uniform = mapped.every(
            (m) =>
              Math.abs(m.diameter_mm - first.diameter_mm) < 0.05 &&
              Math.abs(m.depth_mm - first.depth_mm) < 0.05 &&
              m.kind === first.kind,
          )
          if (uniform) {
            form.diameter_mm = Number(first.diameter_mm.toFixed(2))
            form.depth_mm = Number(first.depth_mm.toFixed(2))
            const startOff = Number(Math.max(0, first.s).toFixed(2))
            const endOff = Number(Math.max(0, span - last.s).toFixed(2))

            // 1. Try saved metadata first if it reproduces the exact holes
            let matched = false
            if (savedMeta && savedMeta.preset === knownPreset) {
              form.layout_mode = savedMeta.layout_mode || 'symmetric_ends'
              form.start_offset_mm = savedMeta.start_offset_mm ?? startOff
              form.end_offset_mm = savedMeta.end_offset_mm ?? endOff
              form.step_mm = savedMeta.step_mm ?? 32
              form.count = savedMeta.count ?? mapped.length
              if (holesMatchGeometry(holes, buildGeometryForPreset(knownPreset).holes)) {
                matched = true
              }
            }

            // 2. Infer layout mode from hole geometry
            if (!matched) {
              form.start_offset_mm = startOff
              form.end_offset_mm = endOff
              form.count = mapped.length
              const step = mapped.length >= 2 ? Number(Math.max(1, mapped[1].s - mapped[0].s).toFixed(2)) : 32
              const equalStep = mapped.length >= 2 && mapped.every((m, idx) =>
                idx === 0 || Math.abs((m.s - mapped[idx - 1].s) - step) < 0.2,
              )

              const candidates = []
              if (mapped.length === 1) {
                candidates.push({ layout_mode: 'from_start', start_offset_mm: startOff, end_offset_mm: endOff, step_mm: 32, count: 1 })
                candidates.push({ layout_mode: 'symmetric_ends', start_offset_mm: startOff, end_offset_mm: endOff, step_mm: 32, count: 1 })
              } else if (mapped.length === 2) {
                if (knownPreset === 'master32_row') {
                  candidates.push({ layout_mode: 'row_step32', start_offset_mm: startOff, end_offset_mm: endOff, step_mm: step, count: 2 })
                  candidates.push({ layout_mode: 'from_start', start_offset_mm: startOff, end_offset_mm: endOff, step_mm: step, count: 2 })
                }
                candidates.push({ layout_mode: 'symmetric_ends', start_offset_mm: startOff, end_offset_mm: endOff, step_mm: 32, count: 2 })
              } else if (mapped.length === 3) {
                candidates.push({ layout_mode: 'symmetric_with_middle', start_offset_mm: startOff, end_offset_mm: endOff, step_mm: 32, count: 3 })
                if (equalStep) {
                  candidates.push({ layout_mode: 'row_step32', start_offset_mm: startOff, end_offset_mm: endOff, step_mm: step, count: 3 })
                  candidates.push({ layout_mode: 'from_start', start_offset_mm: startOff, end_offset_mm: endOff, step_mm: step, count: 3 })
                }
              } else if (equalStep) {
                candidates.push({ layout_mode: 'row_step32', start_offset_mm: startOff, end_offset_mm: endOff, step_mm: step, count: mapped.length })
                candidates.push({ layout_mode: 'from_start', start_offset_mm: startOff, end_offset_mm: endOff, step_mm: step, count: mapped.length })
              }

              for (const cand of candidates) {
                form.layout_mode = cand.layout_mode
                form.start_offset_mm = cand.start_offset_mm
                form.end_offset_mm = cand.end_offset_mm
                form.step_mm = cand.step_mm
                form.count = cand.count
                if (holesMatchGeometry(holes, buildGeometryForPreset(knownPreset).holes)) {
                  matched = true
                  break
                }
              }
            }

            if (matched) {
              resolvedPreset = knownPreset
            }
          }
        }
      }
    }

    form.preset = resolvedPreset
    showAddForm.value = true
  } finally {
    suppressFormWatchers = false
  }
}

async function submitAddForm() {
  if (isEditing.value && editingDrilling.value) {
    const geom = previewGeometry.value
    const editedId = editingDrilling.value.id
    const ok = await tree.updateDrilling(editingDrilling.value, {
      name: form.name.trim() || editingDrilling.value.name,
      face_number: Number(form.face_number),
      preset: form.preset,
      line: {
        start_u_mm: Number(geom.line.start_u_mm),
        start_v_mm: Number(geom.line.start_v_mm),
        end_u_mm: Number(geom.line.end_u_mm),
        end_v_mm: Number(geom.line.end_v_mm),
      },
      holes: geom.holes.map((h) => ({
        u_mm: Number(h.u_mm),
        v_mm: Number(h.v_mm),
        diameter_mm: Number(h.diameter_mm),
        depth_mm: Number(h.depth_mm),
        kind: h.kind || 'custom',
      })),
      reference_edge: isFlatFace.value && form.preset !== 'custom' ? Number(form.reference_edge) : null,
      edge_offset_mm: isFlatFace.value && form.preset !== 'custom' ? Number(form.edge_offset_mm) : null,
    })
    if (ok) {
      saveDrillingFormMeta(editedId)
      closeForm()
    }
    return
  }

  const payload = {
    panel_id: props.panel.id,
    face_number: Number(form.face_number),
    preset: form.preset,
    name: form.name.trim() || null,
    apply_immediately: Boolean(form.apply_immediately),
  }

  if (form.preset === 'custom') {
    payload.line = {
      start_u_mm: Number(form.custom_line.start_u_mm),
      start_v_mm: Number(form.custom_line.start_v_mm),
      end_u_mm: Number(form.custom_line.end_u_mm),
      end_v_mm: Number(form.custom_line.end_v_mm),
    }
    payload.holes = form.custom_holes.map((h) => ({
      u_mm: Number(h.u_mm),
      v_mm: Number(h.v_mm),
      diameter_mm: Number(h.diameter_mm),
      depth_mm: Number(h.depth_mm),
      kind: h.kind || 'custom',
    }))
  } else {
    payload.start_offset_mm = Number(form.start_offset_mm)
    payload.end_offset_mm = Number(form.end_offset_mm)
    payload.step_mm = Number(form.step_mm)
    payload.layout_mode = form.layout_mode
    payload.diameter_mm = Number(form.diameter_mm)
    payload.depth_mm = Number(form.depth_mm)
    if (form.layout_mode === 'from_start') payload.count = Number(form.count)
    if (isEdgeFace.value) {
      payload.thickness_offset_mm = Number(form.thickness_offset_mm)
    } else {
      payload.reference_edge = Number(form.reference_edge)
      payload.edge_offset_mm = Number(form.edge_offset_mm)
    }
    if (isPairPreset.value) {
      payload.rastex_first = Boolean(form.rastex_first)
      payload.dowel_diameter_mm = Number(form.dowel_diameter_mm)
      payload.dowel_depth_mm = Number(form.dowel_depth_mm)
    }
    if (form.preset === 'rastex15_cam') {
      payload.create_paired_edge_drilling = Boolean(form.create_paired_edge_drilling)
    }
  }

  const existingIds = new Set(drillings.value.map((d) => d.id))
  const ok = await tree.createDrilling(props.panel, payload)
  if (ok) {
    const added = drillings.value.find((d) => !existingIds.has(d.id) && d.face_number === Number(form.face_number))
    if (added) saveDrillingFormMeta(added.id)
    closeForm()
  }
}

function startEditSingleHole(drilling, hIdx) {
  const key = holeSelectionId(drilling, hIdx)
  if (editingHoleKey.value === key) {
    editingHoleKey.value = ''
    return
  }
  const h = drilling.holes[hIdx]
  if (!h) return
  editingHoleKey.value = key
  editHoleDraft.u_mm = h.u_mm
  editHoleDraft.v_mm = h.v_mm
  editHoleDraft.diameter_mm = h.diameter_mm
  editHoleDraft.depth_mm = h.depth_mm
  editHoleDraft.kind = h.kind || 'custom'
}

async function submitEditSingleHole(drilling, hIdx) {
  const updatedHole = {
    u_mm: Number(editHoleDraft.u_mm),
    v_mm: Number(editHoleDraft.v_mm),
    diameter_mm: Number(editHoleDraft.diameter_mm),
    depth_mm: Number(editHoleDraft.depth_mm),
    kind: editHoleDraft.kind || 'custom',
  }
  const holes = drilling.holes.map((item, idx) => (idx === hIdx ? updatedHole : item))
  const ok = await tree.updateDrilling(drilling, {
    name: drilling.name,
    face_number: drilling.face_number,
    preset: drilling.preset,
    line: drilling.line,
    holes,
    reference_edge: drilling.reference_edge ?? null,
    edge_offset_mm: drilling.edge_offset_mm ?? null,
  })
  if (ok) editingHoleKey.value = ''
}

function toggleHolesList(drillingId) {
  openHoles[drillingId] = !openHoles[drillingId]
}

function startAddSingleHole(drilling) {
  addingHoleFor.value = addingHoleFor.value === drilling.id ? '' : drilling.id
  const last = drilling.holes[drilling.holes.length - 1]
  newHoleDraft.u_mm = last ? Number((last.u_mm + 32).toFixed(1)) : 37
  newHoleDraft.v_mm = last ? last.v_mm : Number((faceDims(drilling.face_number).vMax / 2).toFixed(1))
  newHoleDraft.diameter_mm = last ? last.diameter_mm : 8
  newHoleDraft.depth_mm = last ? last.depth_mm : 12
  newHoleDraft.kind = last ? last.kind : 'custom'
}

async function submitSingleHole(drilling) {
  const holes = [
    ...drilling.holes,
    {
      u_mm: Number(newHoleDraft.u_mm),
      v_mm: Number(newHoleDraft.v_mm),
      diameter_mm: Number(newHoleDraft.diameter_mm),
      depth_mm: Number(newHoleDraft.depth_mm),
      kind: newHoleDraft.kind || 'custom',
    },
  ]
  const ok = await tree.updateDrilling(drilling, {
    name: drilling.name,
    face_number: drilling.face_number,
    preset: drilling.preset,
    line: drilling.line,
    holes,
    reference_edge: drilling.reference_edge ?? null,
    edge_offset_mm: drilling.edge_offset_mm ?? null,
  })
  if (ok) addingHoleFor.value = ''
}

function removeSingleHole(drilling, holeIndex) {
  if (drilling.holes.length <= 1) {
    return tree.deleteDrilling(drilling)
  }
  const holes = drilling.holes.filter((_, idx) => idx !== holeIndex)
  return tree.updateDrilling(drilling, {
    name: drilling.name,
    face_number: drilling.face_number,
    preset: drilling.preset,
    line: drilling.line,
    holes,
    reference_edge: drilling.reference_edge ?? null,
    edge_offset_mm: drilling.edge_offset_mm ?? null,
  })
}

function focusAndSelect(objectId) {
  const target = document.querySelector(`[data-object-id="${CSS.escape(objectId)}"]`)
  if (target) {
    const focusable = target.matches('[tabindex]') ? target : target.querySelector('[tabindex]')
    focusable?.focus({ preventScroll: false })
    target.scrollIntoView({ block: 'nearest' })
  }
  tree.select(objectId)
}

function onHoleKeydown(event, drilling, hIdx) {
  if (event.target?.closest?.('input, select, textarea, button')) return
  const count = drilling.holes.length
  if (count === 0) return

  let nextIdx = null
  if (event.key === 'ArrowDown') nextIdx = Math.min(count - 1, hIdx + 1)
  else if (event.key === 'ArrowUp') nextIdx = Math.max(0, hIdx - 1)
  else if (event.key === 'Home') nextIdx = 0
  else if (event.key === 'End') nextIdx = count - 1
  else if (event.key === 'Enter' || event.key === ' ') {
    event.preventDefault()
    event.stopPropagation()
    tree.select(holeSelectionId(drilling, hIdx))
    return
  }

  if (nextIdx === null) return
  event.preventDefault()
  event.stopPropagation()
  if (nextIdx !== hIdx) {
    focusAndSelect(holeSelectionId(drilling, nextIdx))
  }
}

function onDrillingKeydown(event, dIdx) {
  if (event.target?.closest?.('input, select, textarea, button')) return
  const list = drillings.value
  if (list.length === 0) return

  let nextIdx = null
  if (event.key === 'ArrowDown') nextIdx = Math.min(list.length - 1, dIdx + 1)
  else if (event.key === 'ArrowUp') nextIdx = Math.max(0, dIdx - 1)
  else if (event.key === 'Home') nextIdx = 0
  else if (event.key === 'End') nextIdx = list.length - 1
  else if (event.key === 'Enter' || event.key === ' ') {
    event.preventDefault()
    event.stopPropagation()
    tree.select(list[dIdx].id)
    return
  }

  if (nextIdx === null) return
  event.preventDefault()
  event.stopPropagation()
  if (nextIdx !== dIdx) {
    focusAndSelect(list[nextIdx].id)
  }
}

const holeKindLabel = (kind) => {
  switch (kind) {
    case 'rastex_cam': return 'Rastex чашка'
    case 'rastex_edge': return 'Rastex ввод'
    case 'rastex_bolt': return 'Rastex шток'
    case 'dowel': return 'Шкант'
    case 'system32': return 'Мастер 32'
    default: return 'Отверстие'
  }
}
</script>

<template>
  <div class="drilling-subtree" @click.stop>
    <div class="drilling-subtree-header">
      <div class="face-legend" title="Нумерованные грани панели">
        <span class="drilling-label">Грани:</span>
        <span
          v-for="face in faces"
          :key="face.number"
          class="face-chip"
          :class="[
            face.kind === 'face' ? 'face-chip-flat' : 'face-chip-edge',
            { 'face-chip-base': isBaseFaceNumber(face.number) },
          ]"
          :title="`${face.number}: ${face.label} — ${tree.formatNumber(faceDims(face.number).uMax)}×${tree.formatNumber(faceDims(face.number).vMax)} мм${face.edge_mm != null ? ` · кромка ${tree.formatEdge(face.edge_mm)} мм` : ''}${isBaseFaceNumber(face.number) ? ' · базовая грань отсчёта' : ''}`"
        >
          <strong>{{ face.number }}</strong> {{ face.code }}<template v-if="face.edge_mm != null"> · {{ tree.formatEdge(face.edge_mm) }}</template>
        </span>
      </div>
      <div class="drilling-header-actions">
        <button
          v-if="anyUnapplied"
          class="button button-primary button-xs"
          type="button"
          :disabled="isBusy"
          title="Прорезать отверстия всех присадок этой панели в SketchUp"
          @click="tree.applyPanelDrillings(panel, true)"
        >
          Применить все
        </button>
        <button
          v-if="anyApplied"
          class="button button-secondary button-xs"
          type="button"
          :disabled="isBusy"
          title="Убрать прорезанные отверстия и оставить только линии разметки"
          @click="tree.applyPanelDrillings(panel, false)"
        >
          Сбросить все
        </button>
        <button
          class="button button-secondary button-xs"
          type="button"
          :disabled="isBusy"
          @click="toggleAddForm"
        >
          {{ showAddForm && !isEditing ? 'Скрыть форму' : '+ Присадка' }}
        </button>
      </div>
    </div>

    <div class="base-faces-bar" title="Базовые грани панели, от которых ведутся отсчёты всех линий присадки и отверстий (при переключении существующие отверстия пересчитываются без смещения в 3D)">
      <span class="drilling-label">Базовые грани отсчёта:</span>
      <div v-for="pair in BASE_PAIRS" :key="pair.key" class="base-pair-group">
        <span class="base-pair-label">{{ pair.label }}:</span>
        <div class="base-pair-toggle" role="radiogroup" :aria-label="`Базовая грань по ${pair.label}`">
          <button
            v-for="fNum in pair.faces"
            :key="fNum"
            type="button"
            class="base-face-btn"
            :class="{ active: isBaseFaceNumber(fNum) }"
            :disabled="isBusy || isBaseFaceNumber(fNum)"
            :aria-checked="isBaseFaceNumber(fNum)"
            role="radio"
            @click="tree.setPanelBaseFace(container, panel, fNum)"
          >
            {{ refEdgeShortLabel(fNum) }}
          </button>
        </div>
      </div>
    </div>

    <form v-if="showAddForm" class="drilling-form" :class="{ 'is-editing-form': isEditing }" @submit.prevent="submitAddForm">
      <div class="cutout-form-header">
        <strong>{{ isEditing ? `Редактирование присадки: ${editingDrilling?.name ?? ''}` : 'Новая присадка' }}</strong>
        <button class="edge-batch-btn" type="button" title="Закрыть форму" @click="closeForm">×</button>
      </div>
      <div class="drilling-form-grid">
        <label class="drilling-field drilling-field-wide">
          <span>Шаблон присадки (Мастер 32 / Rastex 15 / Шканты)</span>
          <select v-model="form.preset" class="text-input drilling-select">
            <option v-for="p in PRESETS" :key="p.id" :value="p.id">{{ p.label }}</option>
          </select>
        </label>

        <div class="drilling-field drilling-field-wide">
          <span>Целевая грань панели (1–4 торцы, 5–6 пласти)</span>
          <div class="face-picker" role="radiogroup" aria-label="Номер грани панели">
            <button
              v-for="face in faces"
              :key="face.number"
              type="button"
              class="face-pick-btn"
              :class="{ active: form.face_number === face.number, flat: face.kind === 'face' }"
              :disabled="!isFaceAllowed(face)"
              @click="form.face_number = face.number"
            >
              <strong>{{ face.number }}</strong>
              <span>{{ face.code }}</span>
            </button>
          </div>
        </div>

        <label class="drilling-field drilling-field-wide">
          <span>Название (необязательно)</span>
          <input
            v-model="form.name"
            class="text-input drilling-input"
            type="text"
            maxlength="200"
            placeholder="Сформируется автоматически"
          />
        </label>

        <template v-if="form.preset !== 'custom'">
          <label v-if="isFlatFace" class="drilling-field">
            <span>Базовая грань панели</span>
            <select v-model.number="form.reference_edge" class="text-input drilling-select">
              <option v-for="face in baseEdgeFaces" :key="face.number" :value="face.number">
                {{ face.number }}: {{ face.label }} (база)
              </option>
            </select>
          </label>
          <label v-if="isFlatFace" class="drilling-field">
            <span>Отступ линии от базовой грани, мм</span>
            <input v-model.number="form.edge_offset_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>
          <label v-if="isEdgeFace" class="drilling-field">
            <span>Смещение по толщине (V от {{ faceAxisHint(form.face_number).vBase }}), мм</span>
            <input v-model.number="form.thickness_offset_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>

          <label class="drilling-field">
            <span>Т-линейка от начала, мм</span>
            <input v-model.number="form.start_offset_mm" class="text-input drilling-input" type="number" step="1" min="0" />
          </label>
          <label class="drilling-field">
            <span>Т-линейка от конца, мм</span>
            <input v-model.number="form.end_offset_mm" class="text-input drilling-input" type="number" step="1" min="0" />
          </label>
          <label class="drilling-field">
            <span>Шаг Мастер 32, мм</span>
            <input v-model.number="form.step_mm" class="text-input drilling-input" type="number" step="1" min="1" />
          </label>

          <label v-if="!isPairPreset" class="drilling-field">
            <span>Раскладка по линии</span>
            <select v-model="form.layout_mode" class="text-input drilling-select">
              <option v-for="m in LAYOUT_MODES" :key="m.id" :value="m.id">{{ m.label }}</option>
            </select>
          </label>
          <label v-if="!isPairPreset && form.layout_mode === 'from_start'" class="drilling-field">
            <span>Количество отверстий</span>
            <input v-model.number="form.count" class="text-input drilling-input" type="number" step="1" min="1" max="50" />
          </label>

          <label class="drilling-field">
            <span>{{ isPairPreset ? 'Rastex Ø, мм' : 'Диаметр Ø, мм' }}</span>
            <input v-model.number="form.diameter_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>
          <label class="drilling-field">
            <span>{{ isPairPreset ? 'Rastex глуб., мм' : 'Глубина, мм' }}</span>
            <input v-model.number="form.depth_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>

          <template v-if="isPairPreset">
            <label class="drilling-field">
              <span>Шкант Ø, мм</span>
              <input v-model.number="form.dowel_diameter_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
            </label>
            <label class="drilling-field">
              <span>Шкант глуб., мм</span>
              <input v-model.number="form.dowel_depth_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
            </label>
            <label class="drilling-check drilling-field-wide">
              <input v-model="form.rastex_first" type="checkbox" />
              <span>Rastex 15 ближе к краю (37 мм), шкант на +32 мм (69 мм)</span>
            </label>
          </template>

          <label v-if="!isEditing && form.preset === 'rastex15_cam'" class="drilling-check drilling-field-wide">
            <input v-model="form.create_paired_edge_drilling" type="checkbox" />
            <span>Также создать торцевую присадку ввода штока Ø8×34 на грани {{ refEdgeShortLabel(pairedEdgeTargetNumber) }}</span>
          </label>
        </template>

        <template v-else>
          <div class="drilling-field drilling-field-wide">
            <span>Линия разметки (U1, V1 → U2, V2), мм</span>
            <div class="custom-line-inputs">
              <input v-model.number="form.custom_line.start_u_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="U1" />
              <input v-model.number="form.custom_line.start_v_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="V1" />
              <span>→</span>
              <input v-model.number="form.custom_line.end_u_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="U2" />
              <input v-model.number="form.custom_line.end_v_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="V2" />
            </div>
          </div>
          <div class="drilling-field drilling-field-wide">
            <span>Отверстия (U, V, Ø, глубина), мм</span>
            <div v-for="(hole, idx) in form.custom_holes" :key="idx" class="custom-hole-row">
              <input v-model.number="hole.u_mm" class="text-input drilling-input" type="number" step="0.5" aria-label="U, мм" title="U, мм" />
              <input v-model.number="hole.v_mm" class="text-input drilling-input" type="number" step="0.5" aria-label="V, мм" title="V, мм" />
              <input v-model.number="hole.diameter_mm" class="text-input drilling-input" type="number" step="0.5" min="1" aria-label="Диаметр, мм" title="Ø, мм" />
              <input v-model.number="hole.depth_mm" class="text-input drilling-input" type="number" step="0.5" min="1" aria-label="Глубина, мм" title="Глубина, мм" />
              <button class="edge-batch-btn edge-batch-clear" type="button" :disabled="form.custom_holes.length <= 1" @click="removeCustomHoleRow(idx)">×</button>
            </div>
            <button class="button button-secondary button-xs" type="button" @click="addCustomHoleRow">+ Отверстие</button>
          </div>
        </template>
      </div>

      <div class="drilling-preview-row">
        <div class="drilling-svg-wrap" :title="`Предпросмотр грани ${form.face_number}: ${previewGeometry.uMax}×${previewGeometry.vMax} мм`">
          <svg :viewBox="svgBox.viewBox" class="drilling-svg" preserveAspectRatio="xMidYMid meet">
            <rect
              x="0"
              y="0"
              :width="previewGeometry.uMax"
              :height="previewGeometry.vMax"
              class="svg-face-rect"
              :stroke-width="svgBox.strokeW"
            />
            <line
              v-if="previewRefEdgeLine"
              :x1="previewRefEdgeLine.x1"
              :y1="previewRefEdgeLine.y1"
              :x2="previewRefEdgeLine.x2"
              :y2="previewRefEdgeLine.y2"
              class="svg-ref-edge"
              :stroke-width="svgBox.strokeW * 2.4"
            />
            <line
              :x1="svgTransform.x(previewGeometry.line.start_u_mm)"
              :y1="svgTransform.y(previewGeometry.line.start_v_mm)"
              :x2="svgTransform.x(previewGeometry.line.end_u_mm)"
              :y2="svgTransform.y(previewGeometry.line.end_v_mm)"
              class="svg-drilling-line"
              :stroke-width="svgBox.strokeW * 1.1"
            />
            <circle
              v-for="(hole, idx) in previewGeometry.holes"
              :key="idx"
              :cx="svgTransform.x(hole.u_mm)"
              :cy="svgTransform.y(hole.v_mm)"
              :r="Math.max(hole.diameter_mm / 2, svgBox.strokeW * 1.5)"
              class="svg-hole"
              :class="`kind-${hole.kind}`"
              :stroke-width="svgBox.strokeW"
            />
            <text
              v-for="side in previewSideLabels"
              :key="side.key"
              :x="side.x"
              :y="side.y"
              :text-anchor="side.anchor"
              :dominant-baseline="side.baseline || 'auto'"
              :font-size="svgBox.fontSize"
              class="svg-side-label"
              :class="{ 'is-ref': side.isRef, 'is-base': side.isBase }"
            >
              {{ side.text }}
            </text>
            <line
              :x1="previewAxisArrows.uLine.x1"
              :y1="previewAxisArrows.uLine.y1"
              :x2="previewAxisArrows.uLine.x2"
              :y2="previewAxisArrows.uLine.y2"
              class="svg-axis-u"
              :stroke-width="svgBox.strokeW * 1.5"
            />
            <polygon :points="previewAxisArrows.uHead" class="svg-axis-u-head" />
            <text
              :x="previewAxisArrows.uText.x"
              :y="previewAxisArrows.uText.y"
              :text-anchor="previewAxisArrows.uText.anchor"
              dominant-baseline="central"
              :font-size="svgBox.fontSize * 0.85"
              class="svg-axis-u-text"
            >
              U
            </text>
            <line
              :x1="previewAxisArrows.vLine.x1"
              :y1="previewAxisArrows.vLine.y1"
              :x2="previewAxisArrows.vLine.x2"
              :y2="previewAxisArrows.vLine.y2"
              class="svg-axis-v"
              :stroke-width="svgBox.strokeW * 1.5"
            />
            <polygon :points="previewAxisArrows.vHead" class="svg-axis-v-head" />
            <text
              :x="previewAxisArrows.vText.x"
              :y="previewAxisArrows.vText.y"
              :text-anchor="previewAxisArrows.vText.anchor"
              dominant-baseline="central"
              :font-size="svgBox.fontSize * 0.85"
              class="svg-axis-v-text"
            >
              V
            </text>
          </svg>
        </div>
        <div class="drilling-preview-meta">
          <div><strong>{{ faceLabel(form.face_number) }}</strong> ({{ tree.formatNumber(previewGeometry.uMax) }} × {{ tree.formatNumber(previewGeometry.vMax) }} мм)</div>
          <div v-if="isFlatFace && form.preset !== 'custom'">
            Базовая грань: <strong class="preview-ref-edge">{{ refEdgeShortLabel(form.reference_edge) }}</strong>
            (отступ {{ tree.formatNumber(Number(form.edge_offset_mm) || 0) }} мм)
          </div>
          <div>Отверстий: <strong>{{ previewGeometry.holes.length }}</strong></div>
          <label v-if="!isEditing" class="drilling-check">
            <input v-model="form.apply_immediately" type="checkbox" />
            <span>Сразу прорезать в SketchUp</span>
          </label>
          <div class="drilling-form-buttons">
            <button class="button button-primary button-xs" type="submit" :disabled="isBusy">
              {{ isEditing ? 'Сохранить изменения' : 'Добавить присадку' }}
            </button>
            <button class="button button-secondary button-xs" type="button" @click="closeForm">Отмена</button>
          </div>
        </div>
      </div>
    </form>

    <ul v-if="drillings.length" class="drilling-list">
      <li
        v-for="(drilling, dIdx) in drillings"
        :key="drilling.id"
        :data-object-id="drilling.id"
        class="drilling-item"
        :class="{ applied: drilling.applied, current: tree.selectedObjectId === drilling.id, 'is-editing': editingDrillingId === drilling.id }"
      >
        <div
          class="drilling-item-main"
          tabindex="0"
          title="Выбрать присадку в SketchUp"
          @click="tree.select(drilling.id)"
          @keydown="onDrillingKeydown($event, dIdx)"
        >
          <button
            class="icon-button drilling-expand-btn"
            type="button"
            :aria-expanded="!!openHoles[drilling.id]"
            title="Показать функциональные координаты отверстий"
            @click.stop="toggleHolesList(drilling.id)"
          >
            <span class="chevron" :class="{ open: !!openHoles[drilling.id] }" aria-hidden="true">▸</span>
          </button>
          <span class="face-badge" :class="drilling.face_number >= 5 ? 'flat' : 'edge'">
            {{ faceLabel(drilling.face_number) }}
          </span>
          <div class="drilling-item-info">
            <div class="drilling-item-title">
              <span>{{ drilling.name }}</span>
              <span
                v-if="drilling.reference_edge != null"
                class="ref-edge-badge"
                :title="refEdgeTitle(drilling)"
              >
                от {{ refEdgeShortLabel(drilling.reference_edge) }}<template v-if="drilling.edge_offset_mm != null"> · {{ tree.formatNumber(drilling.edge_offset_mm) }} мм</template>
              </span>
              <span class="drilling-status" :class="drilling.applied ? 'is-applied' : 'is-markup'">
                {{ drilling.applied ? 'Применено' : 'Разметка' }}
              </span>
              <span
                class="sync-bolt-icon"
                :class="{ active: tree.selecting === drilling.id }"
                title="Синхронизация выбора с SketchUp"
                aria-hidden="true"
              >
                <svg viewBox="0 0 16 16" width="13" height="13" fill="currentColor">
                  <path d="M9.5 1.5 3.5 9h4.2L6.5 14.5 12.5 7H8.3l1.2-5.5Z" />
                </svg>
              </span>
            </div>
            <div class="drilling-item-meta">
              Линия ({{ tree.formatNumber(drilling.line.start_u_mm) }}, {{ tree.formatNumber(drilling.line.start_v_mm) }})
              → ({{ tree.formatNumber(drilling.line.end_u_mm) }}, {{ tree.formatNumber(drilling.line.end_v_mm) }}) мм
              · от {{ faceAxisHint(drilling.face_number).uBase }}, {{ faceAxisHint(drilling.face_number).vBase }}
              · {{ drilling.holes.length }} отв.
            </div>
          </div>
          <div class="drilling-item-actions" @click.stop>
            <button
              class="edge-batch-btn"
              :class="{ 'is-active-edit': editingDrillingId === drilling.id }"
              type="button"
              :disabled="isBusy"
              title="Редактировать параметры присадки"
              aria-label="Редактировать присадку"
              @click="startEditDrilling(drilling)"
            >
              ✎
            </button>
            <button
              class="button button-xs"
              :class="drilling.applied ? 'button-secondary' : 'button-primary'"
              type="button"
              :disabled="isBusy"
              :title="drilling.applied ? 'Убрать отверстия из геометрии, оставить разметку' : 'Применить присадку — прорезать отверстия в панели SketchUp'"
              @click="tree.applyDrilling(drilling, !drilling.applied)"
            >
              {{ drilling.applied ? 'Сбросить' : 'Применить' }}
            </button>
            <button
              class="edge-batch-btn edge-batch-clear"
              type="button"
              :disabled="isBusy"
              title="Удалить присадку"
              aria-label="Удалить присадку"
              @click="tree.deleteDrilling(drilling)"
            >
              ×
            </button>
          </div>
        </div>

        <div v-if="openHoles[drilling.id]" class="drilling-holes-box">
          <table class="holes-table">
            <thead>
              <tr>
                <th class="hole-sync-col" aria-label="Синхронизация"></th>
                <th>#</th>
                <th :title="faceAxisHint(drilling.face_number).u">
                  <span class="axis-tag axis-u">U→</span> от {{ faceAxisHint(drilling.face_number).uBase }}
                </th>
                <th :title="faceAxisHint(drilling.face_number).v">
                  <span class="axis-tag axis-v">V↑</span> от {{ faceAxisHint(drilling.face_number).vBase }}
                </th>
                <th>Ø, мм</th>
                <th>Глуб., мм</th>
                <th>Тип</th>
                <th class="hole-del-col"></th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="(hole, hIdx) in drilling.holes"
                :key="hIdx"
                :data-object-id="holeSelectionId(drilling, hIdx)"
                class="hole-row"
                :class="{ current: tree.selectedObjectId === holeSelectionId(drilling, hIdx) }"
                tabindex="0"
                title="Выбрать отверстие в SketchUp"
                @click.stop="tree.select(holeSelectionId(drilling, hIdx))"
                @keydown="onHoleKeydown($event, drilling, hIdx)"
              >
                <td class="hole-sync-col">
                  <span
                    class="sync-bolt-icon"
                    :class="{ active: tree.selecting === holeSelectionId(drilling, hIdx) }"
                    title="Синхронизация выбора с SketchUp"
                    aria-hidden="true"
                  >
                    <svg viewBox="0 0 16 16" width="13" height="13" fill="currentColor">
                      <path d="M9.5 1.5 3.5 9h4.2L6.5 14.5 12.5 7H8.3l1.2-5.5Z" />
                    </svg>
                  </span>
                </td>
                <td>{{ hIdx + 1 }}</td>
                <template v-if="editingHoleKey === holeSelectionId(drilling, hIdx)">
                  <td colspan="6" @click.stop>
                    <form class="add-hole-inline" @submit.prevent="submitEditSingleHole(drilling, hIdx)">
                      <input v-model.number="editHoleDraft.u_mm" class="text-input drilling-input" type="number" step="0.5" :placeholder="`U (${faceAxisHint(drilling.face_number).uBase})`" :title="faceAxisHint(drilling.face_number).u" />
                      <input v-model.number="editHoleDraft.v_mm" class="text-input drilling-input" type="number" step="0.5" :placeholder="`V (${faceAxisHint(drilling.face_number).vBase})`" :title="faceAxisHint(drilling.face_number).v" />
                      <input v-model.number="editHoleDraft.diameter_mm" class="text-input drilling-input" type="number" step="0.5" min="1" placeholder="Ø" title="Ø, мм" />
                      <input v-model.number="editHoleDraft.depth_mm" class="text-input drilling-input" type="number" step="0.5" min="1" placeholder="Глуб." title="Глубина, мм" />
                      <select v-model="editHoleDraft.kind" class="text-input drilling-select" style="width: 112px" title="Тип отверстия">
                        <option v-for="k in HOLE_KINDS" :key="k.id" :value="k.id">{{ k.label }}</option>
                      </select>
                      <button class="button button-primary button-xs" type="submit" :disabled="isBusy">OK</button>
                      <button class="button button-secondary button-xs" type="button" @click="editingHoleKey = ''">×</button>
                    </form>
                  </td>
                </template>
                <template v-else>
                  <td class="numeric">{{ tree.formatNumber(hole.u_mm) }}</td>
                  <td class="numeric">{{ tree.formatNumber(hole.v_mm) }}</td>
                  <td class="numeric">Ø{{ tree.formatNumber(hole.diameter_mm) }}</td>
                  <td class="numeric">{{ tree.formatNumber(hole.depth_mm) }}</td>
                  <td>{{ holeKindLabel(hole.kind) }}</td>
                  <td class="hole-del-col">
                    <div class="shape-row-actions">
                      <button
                        class="edge-batch-btn"
                        type="button"
                        :disabled="isBusy"
                        title="Редактировать отверстие"
                        @click.stop="startEditSingleHole(drilling, hIdx)"
                      >
                        ✎
                      </button>
                      <button
                        class="edge-batch-btn edge-batch-clear"
                        type="button"
                        :disabled="isBusy"
                        title="Удалить отверстие"
                        @click.stop="removeSingleHole(drilling, hIdx)"
                      >
                        ×
                      </button>
                    </div>
                  </td>
                </template>
              </tr>
            </tbody>
          </table>

          <div class="holes-footer">
            <form v-if="addingHoleFor === drilling.id" class="add-hole-inline" @submit.prevent="submitSingleHole(drilling)">
              <input v-model.number="newHoleDraft.u_mm" class="text-input drilling-input" type="number" step="0.5" :placeholder="`U (${faceAxisHint(drilling.face_number).uBase})`" :title="faceAxisHint(drilling.face_number).u" />
              <input v-model.number="newHoleDraft.v_mm" class="text-input drilling-input" type="number" step="0.5" :placeholder="`V (${faceAxisHint(drilling.face_number).vBase})`" :title="faceAxisHint(drilling.face_number).v" />
              <input v-model.number="newHoleDraft.diameter_mm" class="text-input drilling-input" type="number" step="0.5" min="1" placeholder="Ø" title="Ø, мм" />
              <input v-model.number="newHoleDraft.depth_mm" class="text-input drilling-input" type="number" step="0.5" min="1" placeholder="Глуб." title="Глубина, мм" />
              <button class="button button-primary button-xs" type="submit" :disabled="isBusy">OK</button>
              <button class="button button-secondary button-xs" type="button" @click="addingHoleFor = ''">×</button>
            </form>
            <button v-else class="button button-secondary button-xs" type="button" :disabled="isBusy" @click="startAddSingleHole(drilling)">
              + Отверстие
            </button>
          </div>
        </div>
      </li>
    </ul>
    <p v-else-if="!showAddForm" class="drilling-empty">
      Присадок для этой панели пока нет. Нажмите «+ Присадка», чтобы задать линию и отверстия по Мастер 32 (Rastex 15 / шканты).
    </p>
  </div>
</template>
