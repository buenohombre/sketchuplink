<script setup>
import { computed, inject, reactive, ref, watch } from 'vue'

const props = defineProps({
  container: { type: Object, required: true },
  panel: { type: Object, required: true },
})

const tree = inject('containerTree')

const faces = computed(() => tree.panelFaces(props.panel))
const baseFaces = computed(() => tree.panelBaseFaces(props.panel))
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
  { id: 'grid_slots', label: 'Ячеистый стол: ряд пазов вполдерева' },
  { id: 'edge_notch', label: 'Прямоугольный выпил на краю (один или ряд)' },
  { id: 'corner_fillet', label: 'Скругление угла (R)' },
  { id: 'edge_fillets', label: 'Скругление 2 углов на грани (2×R)' },
  { id: 'all_corners_fillet', label: 'Скругление всех 4 углов (4×R)' },
  { id: 'corner_notch', label: 'Прямоугольный выпил угла (Г-вырез)' },
  { id: 'inner_rect', label: 'Внутренний сквозной паз / окно (один или ряд)' },
  { id: 'inner_circle', label: 'Сквозной круглый вырез (Ø, один или ряд)' },
  { id: 'custom', label: 'Произвольные фигуры (ручной ввод)' },
]

const EDGE_POSITION_MODES = [
  { id: 'even_row', label: 'Ряд равномерно по длине (кол-во)' },
  { id: 'step_row', label: 'Ряд с заданным шагом' },
  { id: 'from_start', label: 'Один от начала базовой грани' },
  { id: 'center', label: 'Один по центру грани' },
  { id: 'from_end', label: 'Один от конца грани' },
  { id: 'symmetric_pair', label: 'Два симметричных выпила' },
]

const CORNER_POSITION_MODES = [
  { id: 'start', label: 'Угол в начале грани' },
  { id: 'end', label: 'Угол в конце грани' },
]

const CORNER_NOTCH_MODES = [
  { id: 'start', label: 'Угол в начале грани' },
  { id: 'end', label: 'Угол в конце грани' },
  { id: 'both', label: 'Оба угла на грани' },
]

const cutouts = computed(() => tree.cutoutsForPanel(props.panel.id))
const appliedCount = computed(() => cutouts.value.filter((c) => c.applied).length)
const anyUnapplied = computed(() => cutouts.value.some((c) => !c.applied))
const anyApplied = computed(() => appliedCount.value > 0)
const isBusy = computed(() => !!tree.busy || !!tree.panelBusy[props.panel.id])

const showAddForm = ref(false)
const editingCutoutId = ref('')
const isEditing = computed(() => editingCutoutId.value !== '')
const editingCutout = computed(() =>
  editingCutoutId.value ? cutouts.value.find((c) => c.id === editingCutoutId.value) ?? null : null,
)
let suppressFormWatchers = false

const openShapes = tree.openCutoutShapes
const shapeSelectionId = (cutout, sIdx) => `${cutout.id}:shape:${sIdx}`
const addingShapeFor = ref('')
const editingShapeKey = ref('')
const editShapeDraft = reactive({
  kind: 'rect',
  corner: 'u0_v0',
  radius_mm: 30,
  u_mm: 0,
  v_mm: 0,
  width_u_mm: 18,
  height_v_mm: 50,
  corner_radius_mm: 0,
})
const newShapeDraft = reactive({
  kind: 'rect',
  corner: 'u0_v0',
  radius_mm: 30,
  u_mm: 100,
  v_mm: 0,
  width_u_mm: Number(props.panel.thickness_mm) || 18,
  height_v_mm: 50,
  corner_radius_mm: 0,
})

function adjacentFaceNumbers(faceNumber) {
  if (faceNumber === 5 || faceNumber === 6) return [1, 2, 3, 4]
  if (faceNumber === 1 || faceNumber === 2) return [3, 4, 5, 6]
  return [1, 2, 5, 6]
}

function axisBaseFacesFor(faceNumber) {
  const b = baseFaces.value
  if (faceNumber === 5 || faceNumber === 6) return { uBase: b.w, vBase: b.h }
  if (faceNumber === 1 || faceNumber === 2) return { uBase: b.w, vBase: b.t }
  return { uBase: b.h, vBase: b.t }
}

const oppFace = (n) => ({ 1: 2, 2: 1, 3: 4, 4: 3, 5: 6, 6: 5 })[n] ?? n

const form = reactive({
  preset: 'grid_slots',
  face_number: 5,
  reference_edge: tree.panelBaseFaces(props.panel).h,
  name: '',
  position_mode: 'even_row',
  offset_mm: 80,
  end_offset_mm: 80,
  step_mm: 200,
  count: 4,
  edge_offset_mm: 60,
  width_mm: Number(props.panel.thickness_mm) || 18,
  depth_mm: Number((Number(props.panel.height_mm) / 2).toFixed(1)),
  radius_mm: 30,
  diameter_mm: 60,
  corner_radius_mm: 0,
  apply_immediately: false,
  custom_shapes: [
    { kind: 'fillet', corner: 'u0_v0', radius_mm: 30, u_mm: 50, v_mm: 0, width_u_mm: 18, height_v_mm: 50, corner_radius_mm: 0 },
  ],
})

const validRefFaces = computed(() => {
  const nums = adjacentFaceNumbers(form.face_number)
  return nums.map((n) => faces.value.find((f) => f.number === n)).filter(Boolean)
})

const currentDepthSpan = computed(() => {
  const dims = faceDims(form.face_number)
  const side = resolveSide(form.face_number, form.reference_edge)
  return side === 'v0' || side === 'vMax' ? dims.vMax : dims.uMax
})

function setHalfDepth() {
  form.depth_mm = Number((currentDepthSpan.value / 2).toFixed(2))
}

watch(
  () => form.face_number,
  (faceNum) => {
    if (suppressFormWatchers) return
    const valid = adjacentFaceNumbers(faceNum)
    if (!valid.includes(form.reference_edge)) {
      form.reference_edge = axisBaseFacesFor(faceNum).vBase
    }
    if (form.preset === 'grid_slots') {
      setHalfDepth()
    }
  },
)

watch(
  () => form.reference_edge,
  () => {
    if (suppressFormWatchers) return
    if (form.preset === 'grid_slots') {
      setHalfDepth()
    }
  },
)

watch(
  () => form.preset,
  (presetId) => {
    if (suppressFormWatchers) return
    if (presetId === 'grid_slots') {
      form.position_mode = 'even_row'
      form.width_mm = Number(props.panel.thickness_mm) || 18
      setHalfDepth()
      form.count = 4
    } else if (presetId === 'corner_fillet' || presetId === 'corner_notch') {
      form.position_mode = 'start'
    } else if (presetId === 'inner_rect' || presetId === 'inner_circle') {
      form.position_mode = 'center'
    } else if (presetId === 'edge_notch') {
      form.position_mode = 'from_start'
      form.width_mm = Number(props.panel.thickness_mm) || 18
      form.depth_mm = 50
    }
    if (presetId === 'corner_notch') {
      form.width_mm = 50
      form.depth_mm = 50
    }
    if (presetId === 'inner_rect') {
      form.width_mm = 100
      form.depth_mm = Number(props.panel.thickness_mm) || 18
    }
  },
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

function faceAxisHint(faceNumber) {
  const { uBase, vBase } = axisBaseFacesFor(faceNumber)
  const code = (n) => {
    const f = faces.value.find((item) => item.number === n)
    return f ? `${f.number}·${f.code}` : `${n}`
  }
  return {
    uBase: code(uBase),
    vBase: code(vBase),
  }
}

function resolveSide(faceNumber, refEdge) {
  const { uBase, vBase } = axisBaseFacesFor(faceNumber)
  if (refEdge === vBase) return 'v0'
  if (refEdge === oppFace(vBase)) return 'vMax'
  if (refEdge === uBase) return 'u0'
  return 'uMax'
}

function cornersOfSide(side) {
  if (side === 'v0') return ['u0_v0', 'u1_v0']
  if (side === 'vMax') return ['u0_v1', 'u1_v1']
  if (side === 'u0') return ['u0_v0', 'u0_v1']
  return ['u1_v0', 'u1_v1']
}

function makeRectFromSide(side, uMax, vMax, alongStart, inwardStart, alongSize, inwardSize, cornerRadius) {
  let u = alongStart
  let v = inwardStart
  let wu = alongSize
  let hv = inwardSize
  if (side === 'vMax') {
    v = vMax - inwardStart - inwardSize
  } else if (side === 'u0') {
    u = inwardStart
    v = alongStart
    wu = inwardSize
    hv = alongSize
  } else if (side === 'uMax') {
    u = uMax - inwardStart - inwardSize
    v = alongStart
    wu = inwardSize
    hv = alongSize
  }
  return {
    kind: 'rect',
    u_mm: Number(u.toFixed(2)),
    v_mm: Number(v.toFixed(2)),
    width_u_mm: Number(wu.toFixed(2)),
    height_v_mm: Number(hv.toFixed(2)),
    corner_radius_mm: cornerRadius > 0 ? Number(cornerRadius.toFixed(2)) : null,
  }
}

function makeCircleFromSide(side, uMax, vMax, alongCenter, inwardCenter, radius) {
  let u = alongCenter
  let v = inwardCenter
  if (side === 'vMax') {
    v = vMax - inwardCenter
  } else if (side === 'u0') {
    u = inwardCenter
    v = alongCenter
  } else if (side === 'uMax') {
    u = uMax - inwardCenter
    v = alongCenter
  }
  return {
    kind: 'circle',
    u_mm: Number(u.toFixed(2)),
    v_mm: Number(v.toFixed(2)),
    radius_mm: Number(radius.toFixed(2)),
  }
}

function computeAlongStarts(alongSpan, width, startOffset, endOffset, stepMm, count, mode) {
  if (mode === 'center') return [(alongSpan - width) / 2]
  if (mode === 'from_end') return [alongSpan - endOffset - width]
  if (mode === 'symmetric_pair') {
    const first = startOffset
    const last = alongSpan - endOffset - width
    return last > first + 0.5 ? [first, last] : [(alongSpan - width) / 2]
  }
  if (mode === 'even_row') {
    const n = Math.max(1, Math.min(100, Number(count) || 3))
    const first = startOffset
    const last = alongSpan - endOffset - width
    if (n <= 1 || last <= first + 0.5) return [first + Math.max(0, last - first) / 2]
    const list = []
    for (let i = 0; i < n; i++) list.push(first + ((last - first) * i) / (n - 1))
    return list
  }
  if (mode === 'step_row') {
    const gap = Math.max(1, Number(stepMm) || 200)
    const pitch = width + gap
    const fixedCount = Number(count) > 0 ? Math.min(100, Number(count)) : 0
    const list = []
    if (startOffset <= 0.001 && endOffset <= 0.001) {
      const usable = alongSpan - width
      const n = fixedCount > 0
        ? fixedCount
        : usable >= 0
          ? Math.min(100, Math.floor((usable + 0.01) / pitch) + 1)
          : 1
      const first = (alongSpan - (n - 1) * pitch - width) / 2
      for (let i = 0; i < n; i++) list.push(first + i * pitch)
      return list
    }
    if (fixedCount > 0) {
      for (let i = 0; i < fixedCount; i++) list.push(startOffset + i * pitch)
    } else {
      const maxStart = alongSpan - endOffset - width
      for (let s = startOffset; s <= maxStart + 0.01 && list.length < 100; s += pitch) {
        list.push(s)
      }
    }
    return list.length > 0 ? list : [startOffset]
  }
  return [startOffset]
}

function computeAlongCenters(alongSpan, radius, startOffset, endOffset, stepMm, count, mode) {
  if (mode === 'from_start') return [startOffset]
  if (mode === 'from_end') return [alongSpan - endOffset]
  if (mode === 'symmetric_pair') {
    const first = startOffset
    const last = alongSpan - endOffset
    return last > first + 0.5 ? [first, last] : [alongSpan / 2]
  }
  if (mode === 'even_row') {
    const n = Math.max(1, Math.min(100, Number(count) || 3))
    const first = startOffset
    const last = alongSpan - endOffset
    if (n <= 1 || last <= first + 0.5) return [(first + last) / 2]
    const list = []
    for (let i = 0; i < n; i++) list.push(first + ((last - first) * i) / (n - 1))
    return list
  }
  if (mode === 'step_row') {
    const gap = Math.max(1, Number(stepMm) || 100)
    const pitch = 2 * radius + gap
    const fixedCount = Number(count) > 0 ? Math.min(100, Number(count)) : 0
    const list = []
    if (startOffset <= 0.001 && endOffset <= 0.001) {
      const usable = alongSpan - 2 * radius
      const n = fixedCount > 0
        ? fixedCount
        : usable >= 0
          ? Math.min(100, Math.floor((usable + 0.01) / pitch) + 1)
          : 1
      const first = (alongSpan - (n - 1) * pitch) / 2
      for (let i = 0; i < n; i++) list.push(first + i * pitch)
      return list
    }
    if (fixedCount > 0) {
      for (let i = 0; i < fixedCount; i++) list.push(startOffset + i * pitch)
    } else {
      const maxCenter = alongSpan - endOffset
      for (let c = startOffset; c <= maxCenter + 0.01 && list.length < 100; c += pitch) {
        list.push(c)
      }
    }
    return list.length > 0 ? list : [startOffset]
  }
  return [alongSpan / 2]
}

const previewGeometry = computed(() => {
  const dims = faceDims(form.face_number)
  const side = resolveSide(form.face_number, form.reference_edge)
  const alongSpan = side === 'v0' || side === 'vMax' ? dims.uMax : dims.vMax
  const shapes = []

  if (form.preset === 'custom') {
    for (const s of form.custom_shapes) {
      if (s.kind === 'fillet') {
        shapes.push({ kind: 'fillet', corner: s.corner || 'u0_v0', radius_mm: Number(s.radius_mm) || 10 })
      } else if (s.kind === 'rect') {
        shapes.push({
          kind: 'rect',
          u_mm: Number(s.u_mm) || 0,
          v_mm: Number(s.v_mm) || 0,
          width_u_mm: Number(s.width_u_mm) || 10,
          height_v_mm: Number(s.height_v_mm) || 10,
          corner_radius_mm: Number(s.corner_radius_mm) || 0,
        })
      } else if (s.kind === 'circle') {
        shapes.push({
          kind: 'circle',
          u_mm: Number(s.u_mm) || 0,
          v_mm: Number(s.v_mm) || 0,
          radius_mm: Number(s.radius_mm) || 10,
        })
      }
    }
    return { ...dims, shapes }
  }

  const [startCorner, endCorner] = cornersOfSide(side)
  if (form.preset === 'corner_fillet') {
    const r = Math.max(1, Number(form.radius_mm) || 30)
    shapes.push({ kind: 'fillet', corner: form.position_mode === 'end' ? endCorner : startCorner, radius_mm: r })
  } else if (form.preset === 'edge_fillets') {
    const r = Math.max(1, Number(form.radius_mm) || 30)
    shapes.push({ kind: 'fillet', corner: startCorner, radius_mm: r })
    shapes.push({ kind: 'fillet', corner: endCorner, radius_mm: r })
  } else if (form.preset === 'all_corners_fillet') {
    const r = Math.max(1, Number(form.radius_mm) || 30)
    for (const c of ['u0_v0', 'u1_v0', 'u0_v1', 'u1_v1']) {
      shapes.push({ kind: 'fillet', corner: c, radius_mm: r })
    }
  } else if (form.preset === 'grid_slots' || form.preset === 'edge_notch') {
    const w = Math.max(1, Number(form.width_mm) || 18)
    const d = Math.max(1, Number(form.depth_mm) || 50)
    const startOff = Math.max(0, Number(form.offset_mm) || 0)
    const endOff = Math.max(0, Number(form.end_offset_mm) || 0)
    const cr = Math.max(0, Number(form.corner_radius_mm) || 0)
    const starts = computeAlongStarts(alongSpan, w, startOff, endOff, form.step_mm, form.count, form.position_mode)
    for (const s0 of starts) {
      shapes.push(makeRectFromSide(side, dims.uMax, dims.vMax, s0, 0, w, d, cr))
    }
  } else if (form.preset === 'corner_notch') {
    const w = Math.max(1, Number(form.width_mm) || 50)
    const d = Math.max(1, Number(form.depth_mm) || 50)
    const cr = Math.max(0, Number(form.corner_radius_mm) || 0)
    if (form.position_mode === 'start' || form.position_mode === 'both') {
      shapes.push(makeRectFromSide(side, dims.uMax, dims.vMax, 0, 0, w, d, cr))
    }
    if (form.position_mode === 'end' || form.position_mode === 'both') {
      shapes.push(makeRectFromSide(side, dims.uMax, dims.vMax, alongSpan - w, 0, w, d, cr))
    }
  } else if (form.preset === 'inner_rect') {
    const w = Math.max(1, Number(form.width_mm) || 100)
    const d = Math.max(1, Number(form.depth_mm) || 18)
    const eOff = Math.max(1, Number(form.edge_offset_mm) || 60)
    const startOff = Math.max(0, Number(form.offset_mm) || 0)
    const endOff = Math.max(0, Number(form.end_offset_mm) || 0)
    const cr = Math.max(0, Number(form.corner_radius_mm) || 0)
    const starts = computeAlongStarts(alongSpan, w, startOff, endOff, form.step_mm, form.count, form.position_mode)
    for (const s0 of starts) {
      shapes.push(makeRectFromSide(side, dims.uMax, dims.vMax, s0, eOff, w, d, cr))
    }
  } else if (form.preset === 'inner_circle') {
    const r = Math.max(1, (Number(form.diameter_mm) || 60) / 2)
    const eOff = Math.max(1, Number(form.edge_offset_mm) || 60)
    const startOff = Math.max(0, Number(form.offset_mm) || 0)
    const endOff = Math.max(0, Number(form.end_offset_mm) || 0)
    const centers = computeAlongCenters(alongSpan, r, startOff, endOff, form.step_mm, form.count, form.position_mode)
    for (const c of centers) {
      shapes.push(makeCircleFromSide(side, dims.uMax, dims.vMax, c, eOff, r))
    }
  }

  let gapMm = null
  if (shapes.length >= 2) {
    const a = shapes[0]
    const b = shapes[1]
    if (a.kind === 'rect' && b.kind === 'rect') {
      const du = Math.abs(b.u_mm - a.u_mm)
      const dv = Math.abs(b.v_mm - a.v_mm)
      const g = du >= dv
        ? Math.max(a.u_mm, b.u_mm) - (Math.min(a.u_mm, b.u_mm) + a.width_u_mm)
        : Math.max(a.v_mm, b.v_mm) - (Math.min(a.v_mm, b.v_mm) + a.height_v_mm)
      if (g >= 0) gapMm = Number(g.toFixed(1))
    } else if (a.kind === 'circle' && b.kind === 'circle') {
      const g = Math.hypot(b.u_mm - a.u_mm, b.v_mm - a.v_mm) - a.radius_mm - b.radius_mm
      if (g >= 0) gapMm = Number(g.toFixed(1))
    }
  }

  return { ...dims, shapes, gapMm }
})

const isFlatFace = computed(() => form.face_number === 5 || form.face_number === 6)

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
  const g = previewGeometry.value
  const ref = form.reference_edge
  if (isFlatFace.value) {
    if (ref === 1) return { x1: 0, y1: g.vMax, x2: g.uMax, y2: g.vMax }
    if (ref === 2) return { x1: 0, y1: 0, x2: g.uMax, y2: 0 }
    if (ref === 3) return { x1: 0, y1: 0, x2: 0, y2: g.vMax }
    if (ref === 4) return { x1: g.uMax, y1: 0, x2: g.uMax, y2: g.vMax }
  } else {
    const isWEdge = form.face_number === 1 || form.face_number === 2
    if (ref === 6) return { x1: 0, y1: g.vMax, x2: g.uMax, y2: g.vMax }
    if (ref === 5) return { x1: 0, y1: 0, x2: g.uMax, y2: 0 }
    if (ref === (isWEdge ? 3 : 1)) return { x1: 0, y1: 0, x2: 0, y2: g.vMax }
    if (ref === (isWEdge ? 4 : 2)) return { x1: g.uMax, y1: 0, x2: g.uMax, y2: g.vMax }
  }
  return null
})

const previewSideLabels = computed(() => {
  const g = previewGeometry.value
  const fs = svgBox.value.fontSize
  const b = baseFaces.value
  const activeRef = form.reference_edge

  if (isFlatFace.value) {
    return [
      { key: 'top', text: '2 Ш2', x: g.uMax / 2, y: -fs * 0.5, anchor: 'middle', isRef: activeRef === 2, isBase: b.h === 2 },
      { key: 'bottom', text: '1 Ш1', x: g.uMax / 2, y: g.vMax + fs * 1.15, anchor: 'middle', isRef: activeRef === 1, isBase: b.h === 1 },
      { key: 'left', text: '3 В1', x: -fs * 0.45, y: g.vMax / 2, anchor: 'end', baseline: 'central', isRef: activeRef === 3, isBase: b.w === 3 },
      { key: 'right', text: '4 В2', x: g.uMax + fs * 0.45, y: g.vMax / 2, anchor: 'start', baseline: 'central', isRef: activeRef === 4, isBase: b.w === 4 },
    ]
  }

  const isWEdge = form.face_number === 1 || form.face_number === 2
  const leftNum = isWEdge ? 3 : 1
  const rightNum = isWEdge ? 4 : 2
  return [
    { key: 'top', text: '5 Верх', x: g.uMax / 2, y: -fs * 0.5, anchor: 'middle', isRef: activeRef === 5, isBase: b.t === 5 },
    { key: 'bottom', text: '6 Низ', x: g.uMax / 2, y: g.vMax + fs * 1.15, anchor: 'middle', isRef: activeRef === 6, isBase: b.t === 6 },
    { key: 'left', text: isWEdge ? '3 В1' : '1 Ш1', x: -fs * 0.45, y: g.vMax / 2, anchor: 'end', baseline: 'central', isRef: activeRef === leftNum, isBase: isWEdge ? b.w === 3 : b.h === 1 },
    { key: 'right', text: isWEdge ? '4 В2' : '2 Ш2', x: g.uMax + fs * 0.45, y: g.vMax / 2, anchor: 'start', baseline: 'central', isRef: activeRef === rightNum, isBase: isWEdge ? b.w === 4 : b.h === 2 },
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

function filletPreviewPath(shape) {
  const g = previewGeometry.value
  const tf = svgTransform.value
  const r = Math.min(shape.radius_mm, g.uMax, g.vMax)
  const segs = 12
  let pts = []
  if (shape.corner === 'u0_v0') {
    pts.push([0, 0])
    for (let i = 0; i <= segs; i++) {
      const a = 1.5 * Math.PI - (0.5 * Math.PI * i) / segs
      pts.push([r + r * Math.cos(a), r + r * Math.sin(a)])
    }
  } else if (shape.corner === 'u1_v0') {
    pts.push([g.uMax, 0])
    for (let i = 0; i <= segs; i++) {
      const a = (-0.5 * Math.PI * i) / segs
      pts.push([g.uMax - r + r * Math.cos(a), r + r * Math.sin(a)])
    }
  } else if (shape.corner === 'u1_v1') {
    pts.push([g.uMax, g.vMax])
    for (let i = 0; i <= segs; i++) {
      const a = 0.5 * Math.PI - (0.5 * Math.PI * i) / segs
      pts.push([g.uMax - r + r * Math.cos(a), g.vMax - r + r * Math.sin(a)])
    }
  } else {
    pts.push([0, g.vMax])
    for (let i = 0; i <= segs; i++) {
      const a = Math.PI - (0.5 * Math.PI * i) / segs
      pts.push([r + r * Math.cos(a), g.vMax - r + r * Math.sin(a)])
    }
  }
  return pts.map(([u, v], idx) => `${idx === 0 ? 'M' : 'L'} ${tf.x(u)} ${tf.y(v)}`).join(' ') + ' Z'
}

function rectPreviewBox(shape) {
  const tf = svgTransform.value
  const x1 = tf.x(shape.u_mm)
  const x2 = tf.x(shape.u_mm + shape.width_u_mm)
  const y1 = tf.y(shape.v_mm)
  const y2 = tf.y(shape.v_mm + shape.height_v_mm)
  return {
    x: Math.min(x1, x2),
    y: Math.min(y1, y2),
    width: Math.abs(x2 - x1),
    height: Math.abs(y2 - y1),
    rx: shape.corner_radius_mm || 0,
  }
}

function addCustomShapeRow() {
  form.custom_shapes.push({
    kind: 'rect',
    corner: 'u0_v0',
    radius_mm: 30,
    u_mm: 50,
    v_mm: 0,
    width_u_mm: Number(props.panel.thickness_mm) || 18,
    height_v_mm: 50,
    corner_radius_mm: 0,
  })
}

function removeCustomShapeRow(index) {
  if (form.custom_shapes.length > 1) form.custom_shapes.splice(index, 1)
}

function toEditableCustomShape(s) {
  return {
    kind: s.kind || 'rect',
    corner: s.corner || 'u0_v0',
    radius_mm: s.radius_mm ?? 30,
    u_mm: s.u_mm ?? 0,
    v_mm: s.v_mm ?? 0,
    width_u_mm: s.width_u_mm ?? (Number(props.panel.thickness_mm) || 18),
    height_v_mm: s.height_v_mm ?? 50,
    corner_radius_mm: s.corner_radius_mm ?? 0,
  }
}

function toggleAddForm() {
  if (showAddForm.value && !isEditing.value) {
    closeForm()
    return
  }
  editingCutoutId.value = ''
  form.name = ''
  showAddForm.value = true
}

function closeForm() {
  showAddForm.value = false
  editingCutoutId.value = ''
  form.name = ''
}

const CUTOUT_META_KEY = 'sketchupLink.cutoutFormMeta'

function readAllCutoutMeta() {
  try {
    return JSON.parse(localStorage.getItem(CUTOUT_META_KEY) || '{}') || {}
  } catch {
    return {}
  }
}

function loadCutoutFormMeta(cutoutId) {
  return readAllCutoutMeta()[cutoutId] ?? null
}

function saveCutoutFormMeta(cutoutId) {
  if (!cutoutId) return
  try {
    const all = readAllCutoutMeta()
    all[cutoutId] = {
      position_mode: form.position_mode,
      offset_mm: Number(form.offset_mm) || 0,
      end_offset_mm: Number(form.end_offset_mm) || 0,
      step_mm: Number(form.step_mm) || 200,
      count: Number(form.count) || 0,
    }
    localStorage.setItem(CUTOUT_META_KEY, JSON.stringify(all))
  } catch {
    // Ignore storage quota errors
  }
}

function startEditCutout(cutout) {
  if (showAddForm.value && editingCutoutId.value === cutout.id) {
    closeForm()
    return
  }

  suppressFormWatchers = true
  try {
    editingCutoutId.value = cutout.id
    form.face_number = cutout.face_number
    form.reference_edge = cutout.reference_edge
    form.name = cutout.name
    form.custom_shapes = (cutout.shapes?.length ? cutout.shapes : [{ kind: 'rect', u_mm: 50, v_mm: 0, width_u_mm: 18, height_v_mm: 50 }]).map(toEditableCustomShape)

    const dims = faceDims(cutout.face_number)
    const side = resolveSide(cutout.face_number, cutout.reference_edge)
    const alongSpan = side === 'v0' || side === 'vMax' ? dims.uMax : dims.vMax
    const shapes = cutout.shapes || []
    const knownPreset = PRESETS.some((p) => p.id === cutout.preset) ? cutout.preset : 'custom'
    const savedMeta = loadCutoutFormMeta(cutout.id)

    let resolvedPreset = 'custom'
    if (knownPreset === 'corner_fillet' && shapes.length === 1 && shapes[0].kind === 'fillet') {
      resolvedPreset = 'corner_fillet'
      form.radius_mm = shapes[0].radius_mm ?? 30
      const [, endCorner] = cornersOfSide(side)
      form.position_mode = shapes[0].corner === endCorner ? 'end' : 'start'
    } else if (knownPreset === 'edge_fillets' && shapes.length === 2 && shapes.every((s) => s.kind === 'fillet')) {
      resolvedPreset = 'edge_fillets'
      form.radius_mm = shapes[0].radius_mm ?? 30
    } else if (knownPreset === 'all_corners_fillet' && shapes.length === 4 && shapes.every((s) => s.kind === 'fillet')) {
      resolvedPreset = 'all_corners_fillet'
      form.radius_mm = shapes[0].radius_mm ?? 30
    } else if (
      (knownPreset === 'grid_slots' || knownPreset === 'edge_notch' || knownPreset === 'corner_notch' || knownPreset === 'inner_rect') &&
      shapes.length > 0 &&
      shapes.every((s) => s.kind === 'rect')
    ) {
      const mapped = shapes
        .map((s) => {
          if (side === 'v0') return { alongStart: s.u_mm, inwardStart: s.v_mm, alongSize: s.width_u_mm, inwardSize: s.height_v_mm, cr: s.corner_radius_mm || 0 }
          if (side === 'vMax') return { alongStart: s.u_mm, inwardStart: dims.vMax - s.v_mm - s.height_v_mm, alongSize: s.width_u_mm, inwardSize: s.height_v_mm, cr: s.corner_radius_mm || 0 }
          if (side === 'u0') return { alongStart: s.v_mm, inwardStart: s.u_mm, alongSize: s.height_v_mm, inwardSize: s.width_u_mm, cr: s.corner_radius_mm || 0 }
          return { alongStart: s.v_mm, inwardStart: dims.uMax - s.u_mm - s.width_u_mm, alongSize: s.height_v_mm, inwardSize: s.width_u_mm, cr: s.corner_radius_mm || 0 }
        })
        .sort((a, b) => a.alongStart - b.alongStart)

      const first = mapped[0]
      const last = mapped[mapped.length - 1]
      const uniform = mapped.every(
        (m) =>
          Math.abs(m.alongSize - first.alongSize) < 0.05 &&
          Math.abs(m.inwardSize - first.inwardSize) < 0.05 &&
          Math.abs(m.inwardStart - first.inwardStart) < 0.05,
      )

      if (uniform) {
        resolvedPreset = knownPreset
        form.width_mm = Number(first.alongSize.toFixed(2))
        form.depth_mm = Number(first.inwardSize.toFixed(2))
        form.corner_radius_mm = Number(first.cr.toFixed(2))
        form.edge_offset_mm = Number(Math.max(1, first.inwardStart).toFixed(2))
        const startOff = Number(Math.max(0, first.alongStart).toFixed(2))
        const endOff = Number(Math.max(0, alongSpan - (last.alongStart + last.alongSize)).toFixed(2))
        form.offset_mm = startOff
        form.end_offset_mm = endOff
        form.count = mapped.length
        const pitch = mapped.length >= 2
          ? mapped[1].alongStart - mapped[0].alongStart
          : first.alongSize + form.step_mm
        const gap = Number(Math.max(1, pitch - first.alongSize).toFixed(2))
        const equalStep = mapped.length >= 2 && mapped.every((m, idx) =>
          idx === 0 || Math.abs((m.alongStart - mapped[idx - 1].alongStart) - pitch) < 0.15,
        )
        form.step_mm = gap

        if (knownPreset === 'corner_notch') {
          form.position_mode = mapped.length >= 2 ? 'both' : first.alongStart > alongSpan / 2 ? 'end' : 'start'
        } else if (savedMeta?.position_mode === 'step_row' && equalStep && Math.abs((savedMeta.step_mm || 0) - gap) < 0.2) {
          form.position_mode = 'step_row'
          form.step_mm = savedMeta.step_mm
          form.count = savedMeta.count
          form.offset_mm = savedMeta.offset_mm
          form.end_offset_mm = savedMeta.end_offset_mm
        } else if (savedMeta?.position_mode === 'even_row' && mapped.length >= 2) {
          form.position_mode = 'even_row'
        } else if (mapped.length >= 2 && equalStep) {
          const isSymmetric = Math.abs(startOff - endOff) < 0.15
          const isCleanStep = Math.abs(gap - Math.round(gap * 2) / 2) < 0.02
          const centeredFirst = (alongSpan - (mapped.length - 1) * pitch - first.alongSize) / 2
          if (isSymmetric && isCleanStep && Math.abs(startOff - centeredFirst) < 0.15) {
            const maxFit = Math.floor((alongSpan - first.alongSize + 0.01) / pitch) + 1
            form.position_mode = 'step_row'
            form.offset_mm = 0
            form.end_offset_mm = 0
            form.count = mapped.length === maxFit ? 0 : mapped.length
          } else if (!isSymmetric) {
            form.position_mode = 'step_row'
          } else if (mapped.length === 2) {
            form.position_mode = 'symmetric_pair'
          } else {
            form.position_mode = 'even_row'
          }
        } else if (mapped.length === 2) {
          form.position_mode = Math.abs(startOff - endOff) < 1 ? 'symmetric_pair' : 'even_row'
        } else {
          form.position_mode = Math.abs(startOff - endOff) < 1 ? 'center' : 'from_start'
        }
      }
    } else if (knownPreset === 'inner_circle' && shapes.length > 0 && shapes.every((s) => s.kind === 'circle')) {
      const mapped = shapes
        .map((s) => {
          if (side === 'v0') return { along: s.u_mm, inward: s.v_mm, r: s.radius_mm }
          if (side === 'vMax') return { along: s.u_mm, inward: dims.vMax - s.v_mm, r: s.radius_mm }
          if (side === 'u0') return { along: s.v_mm, inward: s.u_mm, r: s.radius_mm }
          return { along: s.v_mm, inward: dims.uMax - s.u_mm, r: s.radius_mm }
        })
        .sort((a, b) => a.along - b.along)

      const first = mapped[0]
      const last = mapped[mapped.length - 1]
      const uniform = mapped.every(
        (m) => Math.abs(m.r - first.r) < 0.05 && Math.abs(m.inward - first.inward) < 0.05,
      )
      if (uniform) {
        resolvedPreset = 'inner_circle'
        form.diameter_mm = Number((first.r * 2).toFixed(2))
        form.edge_offset_mm = Number(Math.max(1, first.inward).toFixed(2))
        const startOff = Number(Math.max(0, first.along).toFixed(2))
        const endOff = Number(Math.max(0, alongSpan - last.along).toFixed(2))
        form.offset_mm = startOff
        form.end_offset_mm = endOff
        form.count = mapped.length
        const pitch = mapped.length >= 2
          ? mapped[1].along - mapped[0].along
          : 2 * first.r + form.step_mm
        const gap = Number(Math.max(1, pitch - 2 * first.r).toFixed(2))
        const equalStep = mapped.length >= 2 && mapped.every((m, idx) =>
          idx === 0 || Math.abs((m.along - mapped[idx - 1].along) - pitch) < 0.15,
        )
        form.step_mm = gap

        if (savedMeta?.position_mode === 'step_row' && equalStep && Math.abs((savedMeta.step_mm || 0) - gap) < 0.2) {
          form.position_mode = 'step_row'
          form.step_mm = savedMeta.step_mm
          form.count = savedMeta.count
          form.offset_mm = savedMeta.offset_mm
          form.end_offset_mm = savedMeta.end_offset_mm
        } else if (savedMeta?.position_mode === 'even_row' && mapped.length >= 2) {
          form.position_mode = 'even_row'
        } else if (mapped.length >= 2 && equalStep) {
          const isSymmetric = Math.abs(startOff - endOff) < 0.15
          const isCleanStep = Math.abs(gap - Math.round(gap * 2) / 2) < 0.02
          const centeredFirst = (alongSpan - (mapped.length - 1) * pitch) / 2
          if (isSymmetric && isCleanStep && Math.abs(startOff - centeredFirst) < 0.15) {
            const maxFit = Math.floor((alongSpan - 2 * first.r + 0.01) / pitch) + 1
            form.position_mode = 'step_row'
            form.offset_mm = 0
            form.end_offset_mm = 0
            form.count = mapped.length === maxFit ? 0 : mapped.length
          } else if (!isSymmetric) {
            form.position_mode = 'step_row'
          } else if (mapped.length === 2) {
            form.position_mode = 'symmetric_pair'
          } else {
            form.position_mode = 'even_row'
          }
        } else if (mapped.length === 2) {
          form.position_mode = Math.abs(startOff - endOff) < 1 ? 'symmetric_pair' : 'even_row'
        } else {
          form.position_mode = Math.abs(startOff - endOff) < 1 ? 'center' : 'from_start'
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
  if (isEditing.value && editingCutout.value) {
    const shapes = previewGeometry.value.shapes.map((s) => {
      if (s.kind === 'fillet') {
        return { kind: 'fillet', corner: s.corner || 'u0_v0', radius_mm: Number(s.radius_mm) }
      }
      if (s.kind === 'circle') {
        return { kind: 'circle', u_mm: Number(s.u_mm), v_mm: Number(s.v_mm), radius_mm: Number(s.radius_mm) }
      }
      return {
        kind: 'rect',
        u_mm: Number(s.u_mm),
        v_mm: Number(s.v_mm),
        width_u_mm: Number(s.width_u_mm),
        height_v_mm: Number(s.height_v_mm),
        corner_radius_mm: Number(s.corner_radius_mm) > 0 ? Number(s.corner_radius_mm) : null,
      }
    })
    const editedId = editingCutout.value.id
    const ok = await tree.updateCutout(editingCutout.value, {
      name: form.name.trim() || editingCutout.value.name,
      face_number: Number(form.face_number),
      reference_edge: Number(form.reference_edge),
      preset: form.preset,
      shapes,
    })
    if (ok) {
      saveCutoutFormMeta(editedId)
      closeForm()
    }
    return
  }

  const payload = {
    panel_id: props.panel.id,
    face_number: Number(form.face_number),
    reference_edge: Number(form.reference_edge),
    preset: form.preset,
    name: form.name.trim() || null,
    apply_immediately: Boolean(form.apply_immediately),
  }

  if (form.preset === 'custom') {
    payload.shapes = form.custom_shapes.map((s) => {
      if (s.kind === 'fillet') {
        return { kind: 'fillet', corner: s.corner || 'u0_v0', radius_mm: Number(s.radius_mm) }
      }
      if (s.kind === 'circle') {
        return { kind: 'circle', u_mm: Number(s.u_mm), v_mm: Number(s.v_mm), radius_mm: Number(s.radius_mm) }
      }
      return {
        kind: 'rect',
        u_mm: Number(s.u_mm),
        v_mm: Number(s.v_mm),
        width_u_mm: Number(s.width_u_mm),
        height_v_mm: Number(s.height_v_mm),
        corner_radius_mm: Number(s.corner_radius_mm) > 0 ? Number(s.corner_radius_mm) : null,
      }
    })
  } else if (form.preset === 'corner_fillet' || form.preset === 'edge_fillets' || form.preset === 'all_corners_fillet') {
    payload.radius_mm = Number(form.radius_mm)
    if (form.preset === 'corner_fillet') payload.position_mode = form.position_mode
  } else if (form.preset === 'grid_slots' || form.preset === 'edge_notch') {
    payload.width_mm = Number(form.width_mm)
    payload.depth_mm = Number(form.depth_mm)
    payload.position_mode = form.position_mode
    payload.offset_mm = Number(form.offset_mm)
    payload.end_offset_mm = Number(form.end_offset_mm)
    if (form.position_mode === 'step_row') {
      payload.step_mm = Number(form.step_mm)
      if (Number(form.count) > 0) payload.count = Number(form.count)
    } else if (form.position_mode === 'even_row') {
      payload.count = Number(form.count)
    }
    if (Number(form.corner_radius_mm) > 0) payload.corner_radius_mm = Number(form.corner_radius_mm)
  } else if (form.preset === 'corner_notch') {
    payload.width_mm = Number(form.width_mm)
    payload.depth_mm = Number(form.depth_mm)
    payload.position_mode = form.position_mode
    if (Number(form.corner_radius_mm) > 0) payload.corner_radius_mm = Number(form.corner_radius_mm)
  } else if (form.preset === 'inner_rect') {
    payload.width_mm = Number(form.width_mm)
    payload.depth_mm = Number(form.depth_mm)
    payload.edge_offset_mm = Number(form.edge_offset_mm)
    payload.position_mode = form.position_mode
    payload.offset_mm = Number(form.offset_mm)
    payload.end_offset_mm = Number(form.end_offset_mm)
    if (form.position_mode === 'step_row') {
      payload.step_mm = Number(form.step_mm)
      if (Number(form.count) > 0) payload.count = Number(form.count)
    } else if (form.position_mode === 'even_row') {
      payload.count = Number(form.count)
    }
    if (Number(form.corner_radius_mm) > 0) payload.corner_radius_mm = Number(form.corner_radius_mm)
  } else if (form.preset === 'inner_circle') {
    payload.radius_mm = Number(form.diameter_mm) / 2
    payload.edge_offset_mm = Number(form.edge_offset_mm)
    payload.position_mode = form.position_mode
    payload.offset_mm = Number(form.offset_mm)
    payload.end_offset_mm = Number(form.end_offset_mm)
    if (form.position_mode === 'step_row') {
      payload.step_mm = Number(form.step_mm)
      if (Number(form.count) > 0) payload.count = Number(form.count)
    } else if (form.position_mode === 'even_row') {
      payload.count = Number(form.count)
    }
  }

  const existingIds = new Set(cutouts.value.map((c) => c.id))
  const ok = await tree.createCutout(props.panel, payload)
  if (ok) {
    const added = cutouts.value.find((c) => !existingIds.has(c.id))
    if (added) saveCutoutFormMeta(added.id)
    closeForm()
  }
}

function startEditSingleShape(cutout, sIdx) {
  const key = shapeSelectionId(cutout, sIdx)
  if (editingShapeKey.value === key) {
    editingShapeKey.value = ''
    return
  }
  const s = cutout.shapes[sIdx]
  if (!s) return
  editingShapeKey.value = key
  editShapeDraft.kind = s.kind || 'rect'
  editShapeDraft.corner = s.corner || 'u0_v0'
  editShapeDraft.radius_mm = s.radius_mm ?? 30
  editShapeDraft.u_mm = s.u_mm ?? 0
  editShapeDraft.v_mm = s.v_mm ?? 0
  editShapeDraft.width_u_mm = s.width_u_mm ?? (Number(props.panel.thickness_mm) || 18)
  editShapeDraft.height_v_mm = s.height_v_mm ?? 50
  editShapeDraft.corner_radius_mm = s.corner_radius_mm ?? 0
}

async function submitEditSingleShape(cutout, sIdx) {
  let updatedShape
  if (editShapeDraft.kind === 'fillet') {
    updatedShape = { kind: 'fillet', corner: editShapeDraft.corner, radius_mm: Number(editShapeDraft.radius_mm) }
  } else if (editShapeDraft.kind === 'circle') {
    updatedShape = {
      kind: 'circle',
      u_mm: Number(editShapeDraft.u_mm),
      v_mm: Number(editShapeDraft.v_mm),
      radius_mm: Number(editShapeDraft.radius_mm),
    }
  } else {
    updatedShape = {
      kind: 'rect',
      u_mm: Number(editShapeDraft.u_mm),
      v_mm: Number(editShapeDraft.v_mm),
      width_u_mm: Number(editShapeDraft.width_u_mm),
      height_v_mm: Number(editShapeDraft.height_v_mm),
      corner_radius_mm: Number(editShapeDraft.corner_radius_mm) > 0 ? Number(editShapeDraft.corner_radius_mm) : null,
    }
  }
  const shapes = cutout.shapes.map((item, idx) => (idx === sIdx ? updatedShape : item))
  const ok = await tree.updateCutout(cutout, {
    name: cutout.name,
    face_number: cutout.face_number,
    reference_edge: cutout.reference_edge,
    preset: cutout.preset,
    shapes,
  })
  if (ok) editingShapeKey.value = ''
}

function toggleShapesList(cutoutId) {
  openShapes[cutoutId] = !openShapes[cutoutId]
}

function startAddSingleShape(cutout) {
  addingShapeFor.value = addingShapeFor.value === cutout.id ? '' : cutout.id
  const last = cutout.shapes[cutout.shapes.length - 1]
  if (last?.kind === 'rect') {
    newShapeDraft.kind = 'rect'
    newShapeDraft.u_mm = Number(((last.u_mm ?? 0) + (last.width_u_mm ?? 18) + 80).toFixed(1))
    newShapeDraft.v_mm = last.v_mm ?? 0
    newShapeDraft.width_u_mm = last.width_u_mm ?? (Number(props.panel.thickness_mm) || 18)
    newShapeDraft.height_v_mm = last.height_v_mm ?? 50
    newShapeDraft.corner_radius_mm = last.corner_radius_mm ?? 0
  } else if (last?.kind === 'circle') {
    newShapeDraft.kind = 'circle'
    newShapeDraft.u_mm = Number(((last.u_mm ?? 50) + 100).toFixed(1))
    newShapeDraft.v_mm = last.v_mm ?? 50
    newShapeDraft.radius_mm = last.radius_mm ?? 30
  } else {
    newShapeDraft.kind = last?.kind || 'rect'
    newShapeDraft.corner = 'u1_v0'
    newShapeDraft.radius_mm = last?.radius_mm ?? 30
  }
}

async function submitSingleShape(cutout) {
  let shape
  if (newShapeDraft.kind === 'fillet') {
    shape = { kind: 'fillet', corner: newShapeDraft.corner, radius_mm: Number(newShapeDraft.radius_mm) }
  } else if (newShapeDraft.kind === 'circle') {
    shape = {
      kind: 'circle',
      u_mm: Number(newShapeDraft.u_mm),
      v_mm: Number(newShapeDraft.v_mm),
      radius_mm: Number(newShapeDraft.radius_mm),
    }
  } else {
    shape = {
      kind: 'rect',
      u_mm: Number(newShapeDraft.u_mm),
      v_mm: Number(newShapeDraft.v_mm),
      width_u_mm: Number(newShapeDraft.width_u_mm),
      height_v_mm: Number(newShapeDraft.height_v_mm),
      corner_radius_mm: Number(newShapeDraft.corner_radius_mm) > 0 ? Number(newShapeDraft.corner_radius_mm) : null,
    }
  }
  const ok = await tree.updateCutout(cutout, {
    name: cutout.name,
    face_number: cutout.face_number,
    reference_edge: cutout.reference_edge,
    preset: cutout.preset,
    shapes: [...cutout.shapes, shape],
  })
  if (ok) addingShapeFor.value = ''
}

function removeSingleShape(cutout, shapeIndex) {
  if (cutout.shapes.length <= 1) {
    return tree.deleteCutout(cutout)
  }
  const shapes = cutout.shapes.filter((_, idx) => idx !== shapeIndex)
  return tree.updateCutout(cutout, {
    name: cutout.name,
    face_number: cutout.face_number,
    reference_edge: cutout.reference_edge,
    preset: cutout.preset,
    shapes,
  })
}

function cornerLabel(corner, faceNumber) {
  const { uBase, vBase } = axisBaseFacesFor(faceNumber)
  const code = (n) => faces.value.find((f) => f.number === n)?.code ?? `${n}`
  const u0 = code(uBase)
  const u1 = code(oppFace(uBase))
  const v0 = code(vBase)
  const v1 = code(oppFace(vBase))
  if (corner === 'u0_v0') return `${u0} / ${v0}`
  if (corner === 'u1_v0') return `${u1} / ${v0}`
  if (corner === 'u0_v1') return `${u0} / ${v1}`
  if (corner === 'u1_v1') return `${u1} / ${v1}`
  return corner || '—'
}

function shapeKindLabel(kind) {
  if (kind === 'fillet') return 'Скругление'
  if (kind === 'rect') return 'Прямоуг. выпил'
  if (kind === 'circle') return 'Круглый вырез'
  return kind
}

function shapeSummaryText(shape, faceNumber) {
  if (shape.kind === 'fillet') {
    return `R${tree.formatNumber(shape.radius_mm)} · угол ${cornerLabel(shape.corner, faceNumber)}`
  }
  if (shape.kind === 'rect') {
    const cr = shape.corner_radius_mm ? ` · r${tree.formatNumber(shape.corner_radius_mm)}` : ''
    return `${tree.formatNumber(shape.width_u_mm)}×${tree.formatNumber(shape.height_v_mm)} мм @ (${tree.formatNumber(shape.u_mm)}, ${tree.formatNumber(shape.v_mm)})${cr}`
  }
  if (shape.kind === 'circle') {
    return `Ø${tree.formatNumber((shape.radius_mm || 0) * 2)} мм @ (${tree.formatNumber(shape.u_mm)}, ${tree.formatNumber(shape.v_mm)})`
  }
  return ''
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

function onCutoutKeydown(event, cIdx) {
  const list = cutouts.value
  if (list.length === 0) return
  let nextIdx = null
  if (event.key === 'ArrowDown') nextIdx = Math.min(list.length - 1, cIdx + 1)
  else if (event.key === 'ArrowUp') nextIdx = Math.max(0, cIdx - 1)
  else if (event.key === 'Home') nextIdx = 0
  else if (event.key === 'End') nextIdx = list.length - 1
  else if (event.key === 'Enter' || event.key === ' ') {
    event.preventDefault()
    event.stopPropagation()
    tree.select(list[cIdx].id)
    return
  }
  if (nextIdx === null) return
  event.preventDefault()
  event.stopPropagation()
  if (nextIdx !== cIdx) focusAndSelect(list[nextIdx].id)
}

function onShapeKeydown(event, cutout, sIdx) {
  const count = cutout.shapes.length
  if (count === 0) return
  let nextIdx = null
  if (event.key === 'ArrowDown') nextIdx = Math.min(count - 1, sIdx + 1)
  else if (event.key === 'ArrowUp') nextIdx = Math.max(0, sIdx - 1)
  else if (event.key === 'Home') nextIdx = 0
  else if (event.key === 'End') nextIdx = count - 1
  else if (event.key === 'Enter' || event.key === ' ') {
    event.preventDefault()
    event.stopPropagation()
    tree.select(shapeSelectionId(cutout, sIdx))
    return
  }
  if (nextIdx === null) return
  event.preventDefault()
  event.stopPropagation()
  if (nextIdx !== sIdx) focusAndSelect(shapeSelectionId(cutout, nextIdx))
}
</script>

<template>
  <div class="drilling-subtree cutout-subtree" @click.stop>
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
          :title="`${face.number}: ${face.label} — ${tree.formatNumber(faceDims(face.number).uMax)}×${tree.formatNumber(faceDims(face.number).vMax)} мм${isBaseFaceNumber(face.number) ? ' · базовая грань отсчёта' : ''}`"
        >
          <strong>{{ face.number }}</strong> {{ face.code }}
        </span>
      </div>
      <div class="drilling-header-actions">
        <button
          v-if="anyUnapplied"
          class="button button-primary button-xs"
          type="button"
          :disabled="isBusy"
          title="Вырезать все сквозные вырезы этой панели в SketchUp"
          @click="tree.applyPanelCutouts(panel, true)"
        >
          Применить все
        </button>
        <button
          v-if="anyApplied"
          class="button button-secondary button-xs"
          type="button"
          :disabled="isBusy"
          title="Убрать прорезанные вырезы из геометрии и оставить только разметку"
          @click="tree.applyPanelCutouts(panel, false)"
        >
          Сбросить все
        </button>
        <button
          class="button button-secondary button-xs"
          type="button"
          :disabled="isBusy"
          @click="toggleAddForm"
        >
          {{ showAddForm && !isEditing ? 'Скрыть форму' : '+ Вырез' }}
        </button>
      </div>
    </div>

    <div class="base-faces-bar" title="Базовые грани панели, от которых ведутся отсчёты всех присадок и вырезов">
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

    <form v-if="showAddForm" class="drilling-form cutout-form" :class="{ 'is-editing-form': isEditing }" @submit.prevent="submitAddForm">
      <div class="cutout-form-header">
        <strong>{{ isEditing ? `Редактирование выреза: ${editingCutout?.name ?? ''}` : 'Новый сквозной вырез' }}</strong>
        <button class="edge-batch-btn" type="button" title="Закрыть форму" @click="closeForm">×</button>
      </div>
      <div class="drilling-form-grid">
        <label class="drilling-field drilling-field-wide">
          <span>Тип сквозного выреза (скругления / пазы / выпилы)</span>
          <select v-model="form.preset" class="text-input drilling-select">
            <option v-for="p in PRESETS" :key="p.id" :value="p.id">{{ p.label }}</option>
          </select>
        </label>

        <div class="drilling-field drilling-field-wide">
          <span>Грань, где будет чертёж вырезов (сквозной проход по нормали)</span>
          <div class="face-picker" role="radiogroup" aria-label="Номер грани чертежа выреза">
            <button
              v-for="face in faces"
              :key="face.number"
              type="button"
              class="face-pick-btn"
              :class="{ active: form.face_number === face.number, flat: face.kind === 'face' }"
              @click="form.face_number = face.number"
            >
              <strong>{{ face.number }}</strong>
              <span>{{ face.code }}</span>
            </button>
          </div>
        </div>

        <div class="drilling-field drilling-field-wide">
          <span>Базовая грань, от которой делается чертёж выреза</span>
          <div class="face-picker" role="radiogroup" aria-label="Базовая грань чертежа выреза">
            <button
              v-for="face in validRefFaces"
              :key="face.number"
              type="button"
              class="face-pick-btn ref-pick-btn"
              :class="{ active: form.reference_edge === face.number }"
              @click="form.reference_edge = face.number"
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

        <!-- Fillet presets -->
        <template v-if="form.preset === 'corner_fillet' || form.preset === 'edge_fillets' || form.preset === 'all_corners_fillet'">
          <label class="drilling-field">
            <span>Радиус скругления R, мм</span>
            <input v-model.number="form.radius_mm" class="text-input drilling-input" type="number" step="1" min="1" />
          </label>
          <label v-if="form.preset === 'corner_fillet'" class="drilling-field">
            <span>Угол на грани {{ refEdgeShortLabel(form.reference_edge) }}</span>
            <select v-model="form.position_mode" class="text-input drilling-select">
              <option v-for="m in CORNER_POSITION_MODES" :key="m.id" :value="m.id">{{ m.label }}</option>
            </select>
          </label>
        </template>

        <!-- Grid slots & edge notch presets -->
        <template v-else-if="form.preset === 'grid_slots' || form.preset === 'edge_notch'">
          <label class="drilling-field">
            <span>Ширина выпила вдоль грани, мм</span>
            <input v-model.number="form.width_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>
          <label class="drilling-field">
            <span>Глубина выпила от грани, мм</span>
            <div class="input-with-chip">
              <input v-model.number="form.depth_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
              <button
                class="edge-batch-btn"
                type="button"
                title="Установить ровно ½ размера панели (соединение вполдерева)"
                @click="setHalfDepth"
              >
                ½
              </button>
            </div>
          </label>
          <label class="drilling-field">
            <span>Расположение вдоль грани</span>
            <select v-model="form.position_mode" class="text-input drilling-select">
              <option v-for="m in EDGE_POSITION_MODES" :key="m.id" :value="m.id">{{ m.label }}</option>
            </select>
          </label>
          <label v-if="form.position_mode === 'even_row' || form.position_mode === 'step_row'" class="drilling-field">
            <span>{{ form.position_mode === 'step_row' ? 'Кол-во (0 = до конца)' : 'Количество пазов' }}</span>
            <input v-model.number="form.count" class="text-input drilling-input" type="number" step="1" :min="form.position_mode === 'step_row' ? 0 : 1" max="100" />
          </label>
          <label v-if="form.position_mode === 'step_row'" class="drilling-field">
            <span>Расстояние между пазами, мм</span>
            <input v-model.number="form.step_mm" class="text-input drilling-input" type="number" step="1" min="1" />
          </label>
          <label v-if="form.position_mode !== 'center' && form.position_mode !== 'from_end'" class="drilling-field">
            <span>Отступ от начала грани, мм</span>
            <input v-model.number="form.offset_mm" class="text-input drilling-input" type="number" step="1" min="0" />
          </label>
          <label v-if="form.position_mode === 'from_end' || form.position_mode === 'symmetric_pair' || form.position_mode === 'even_row' || form.position_mode === 'step_row'" class="drilling-field">
            <span>Отступ от конца грани, мм</span>
            <input v-model.number="form.end_offset_mm" class="text-input drilling-input" type="number" step="1" min="0" />
          </label>
          <label class="drilling-field">
            <span>Скругление внутр. углов, мм</span>
            <input v-model.number="form.corner_radius_mm" class="text-input drilling-input" type="number" step="0.5" min="0" />
          </label>
        </template>

        <!-- Corner notch preset -->
        <template v-else-if="form.preset === 'corner_notch'">
          <label class="drilling-field">
            <span>Длина вдоль грани, мм</span>
            <input v-model.number="form.width_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>
          <label class="drilling-field">
            <span>Глубина от грани, мм</span>
            <input v-model.number="form.depth_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>
          <label class="drilling-field">
            <span>Угол на грани {{ refEdgeShortLabel(form.reference_edge) }}</span>
            <select v-model="form.position_mode" class="text-input drilling-select">
              <option v-for="m in CORNER_NOTCH_MODES" :key="m.id" :value="m.id">{{ m.label }}</option>
            </select>
          </label>
          <label class="drilling-field">
            <span>Скругление внутр. угла, мм</span>
            <input v-model.number="form.corner_radius_mm" class="text-input drilling-input" type="number" step="0.5" min="0" />
          </label>
        </template>

        <!-- Inner rectangular through-slot preset -->
        <template v-else-if="form.preset === 'inner_rect'">
          <label class="drilling-field">
            <span>Длина паза вдоль грани, мм</span>
            <input v-model.number="form.width_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>
          <label class="drilling-field">
            <span>Ширина паза от грани, мм</span>
            <input v-model.number="form.depth_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>
          <label class="drilling-field">
            <span>Отступ от базовой грани, мм</span>
            <input v-model.number="form.edge_offset_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>
          <label class="drilling-field">
            <span>Расположение вдоль грани</span>
            <select v-model="form.position_mode" class="text-input drilling-select">
              <option v-for="m in EDGE_POSITION_MODES" :key="m.id" :value="m.id">{{ m.label }}</option>
            </select>
          </label>
          <label v-if="form.position_mode === 'even_row' || form.position_mode === 'step_row'" class="drilling-field">
            <span>{{ form.position_mode === 'step_row' ? 'Кол-во (0 = до конца)' : 'Количество пазов' }}</span>
            <input v-model.number="form.count" class="text-input drilling-input" type="number" step="1" :min="form.position_mode === 'step_row' ? 0 : 1" max="100" />
          </label>
          <label v-if="form.position_mode === 'step_row'" class="drilling-field">
            <span>Расстояние между пазами, мм</span>
            <input v-model.number="form.step_mm" class="text-input drilling-input" type="number" step="1" min="1" />
          </label>
          <label v-if="form.position_mode !== 'center' && form.position_mode !== 'from_end'" class="drilling-field">
            <span>Отступ от начала грани, мм</span>
            <input v-model.number="form.offset_mm" class="text-input drilling-input" type="number" step="1" min="0" />
          </label>
          <label v-if="form.position_mode === 'from_end' || form.position_mode === 'symmetric_pair' || form.position_mode === 'even_row' || form.position_mode === 'step_row'" class="drilling-field">
            <span>Отступ от конца грани, мм</span>
            <input v-model.number="form.end_offset_mm" class="text-input drilling-input" type="number" step="1" min="0" />
          </label>
          <label class="drilling-field">
            <span>Скругление углов, мм</span>
            <input v-model.number="form.corner_radius_mm" class="text-input drilling-input" type="number" step="0.5" min="0" />
          </label>
        </template>

        <!-- Inner circular through-cutout preset -->
        <template v-else-if="form.preset === 'inner_circle'">
          <label class="drilling-field">
            <span>Диаметр выреза Ø, мм</span>
            <input v-model.number="form.diameter_mm" class="text-input drilling-input" type="number" step="1" min="2" />
          </label>
          <label class="drilling-field">
            <span>Центр от базовой грани, мм</span>
            <input v-model.number="form.edge_offset_mm" class="text-input drilling-input" type="number" step="0.5" min="1" />
          </label>
          <label class="drilling-field">
            <span>Расположение вдоль грани</span>
            <select v-model="form.position_mode" class="text-input drilling-select">
              <option v-for="m in EDGE_POSITION_MODES" :key="m.id" :value="m.id">{{ m.label }}</option>
            </select>
          </label>
          <label v-if="form.position_mode === 'even_row' || form.position_mode === 'step_row'" class="drilling-field">
            <span>{{ form.position_mode === 'step_row' ? 'Кол-во (0 = до конца)' : 'Количество вырезов' }}</span>
            <input v-model.number="form.count" class="text-input drilling-input" type="number" step="1" :min="form.position_mode === 'step_row' ? 0 : 1" max="100" />
          </label>
          <label v-if="form.position_mode === 'step_row'" class="drilling-field">
            <span>Расстояние между вырезами, мм</span>
            <input v-model.number="form.step_mm" class="text-input drilling-input" type="number" step="1" min="1" />
          </label>
          <label v-if="form.position_mode !== 'center' && form.position_mode !== 'from_end'" class="drilling-field">
            <span>Отступ от начала грани, мм</span>
            <input v-model.number="form.offset_mm" class="text-input drilling-input" type="number" step="1" min="0" />
          </label>
          <label v-if="form.position_mode === 'from_end' || form.position_mode === 'symmetric_pair' || form.position_mode === 'even_row' || form.position_mode === 'step_row'" class="drilling-field">
            <span>Отступ от конца грани, мм</span>
            <input v-model.number="form.end_offset_mm" class="text-input drilling-input" type="number" step="1" min="0" />
          </label>
        </template>

        <!-- Custom shapes editor -->
        <template v-else>
          <div class="drilling-field drilling-field-wide">
            <span>Фигуры вырезов (координаты в системе базовых осей U, V), мм</span>
            <div v-for="(s, idx) in form.custom_shapes" :key="idx" class="custom-hole-row">
              <select v-model="s.kind" class="text-input drilling-select" style="width: 120px">
                <option value="fillet">Скругление</option>
                <option value="rect">Прямоугольник</option>
                <option value="circle">Круг</option>
              </select>
              <template v-if="s.kind === 'fillet'">
                <select v-model="s.corner" class="text-input drilling-select" style="width: 110px">
                  <option value="u0_v0">{{ cornerLabel('u0_v0', form.face_number) }}</option>
                  <option value="u1_v0">{{ cornerLabel('u1_v0', form.face_number) }}</option>
                  <option value="u0_v1">{{ cornerLabel('u0_v1', form.face_number) }}</option>
                  <option value="u1_v1">{{ cornerLabel('u1_v1', form.face_number) }}</option>
                </select>
                <input v-model.number="s.radius_mm" class="text-input drilling-input" type="number" step="1" min="1" title="Радиус R, мм" placeholder="R" />
              </template>
              <template v-else-if="s.kind === 'rect'">
                <input v-model.number="s.u_mm" class="text-input drilling-input" type="number" step="0.5" title="U, мм" placeholder="U" />
                <input v-model.number="s.v_mm" class="text-input drilling-input" type="number" step="0.5" title="V, мм" placeholder="V" />
                <input v-model.number="s.width_u_mm" class="text-input drilling-input" type="number" step="0.5" min="1" title="Ширина по U, мм" placeholder="Ш(U)" />
                <input v-model.number="s.height_v_mm" class="text-input drilling-input" type="number" step="0.5" min="1" title="Высота по V, мм" placeholder="В(V)" />
                <input v-model.number="s.corner_radius_mm" class="text-input drilling-input" type="number" step="0.5" min="0" title="Скругление углов, мм" placeholder="r" />
              </template>
              <template v-else>
                <input v-model.number="s.u_mm" class="text-input drilling-input" type="number" step="0.5" title="Центр U, мм" placeholder="U" />
                <input v-model.number="s.v_mm" class="text-input drilling-input" type="number" step="0.5" title="Центр V, мм" placeholder="V" />
                <input v-model.number="s.radius_mm" class="text-input drilling-input" type="number" step="0.5" min="1" title="Радиус R, мм" placeholder="R" />
              </template>
              <button class="edge-batch-btn edge-batch-clear" type="button" :disabled="form.custom_shapes.length <= 1" @click="removeCustomShapeRow(idx)">×</button>
            </div>
            <button class="button button-secondary button-xs" type="button" @click="addCustomShapeRow">+ Фигура</button>
          </div>
        </template>
      </div>

      <div class="drilling-preview-row">
        <div class="drilling-svg-wrap" :title="`Предпросмотр вырезов на грани ${form.face_number}: ${previewGeometry.uMax}×${previewGeometry.vMax} мм`">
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
              class="svg-cutout-ref-edge"
              :stroke-width="svgBox.strokeW * 2.4"
            />
            <template v-for="(shape, idx) in previewGeometry.shapes" :key="idx">
              <path
                v-if="shape.kind === 'fillet'"
                :d="filletPreviewPath(shape)"
                class="svg-cutout-shape"
                :stroke-width="svgBox.strokeW * 1.2"
              />
              <rect
                v-else-if="shape.kind === 'rect'"
                :x="rectPreviewBox(shape).x"
                :y="rectPreviewBox(shape).y"
                :width="rectPreviewBox(shape).width"
                :height="rectPreviewBox(shape).height"
                :rx="rectPreviewBox(shape).rx"
                class="svg-cutout-shape"
                :stroke-width="svgBox.strokeW * 1.2"
              />
              <circle
                v-else-if="shape.kind === 'circle'"
                :cx="svgTransform.x(shape.u_mm)"
                :cy="svgTransform.y(shape.v_mm)"
                :r="Math.max(shape.radius_mm, svgBox.strokeW * 1.5)"
                class="svg-cutout-shape"
                :stroke-width="svgBox.strokeW * 1.2"
              />
            </template>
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
          <div><strong>{{ faceLabel(form.face_number) }}</strong> ({{ tree.formatNumber(previewGeometry.uMax) }} × {{ tree.formatNumber(previewGeometry.vMax) }} мм, сквозной {{ tree.formatNumber(previewGeometry.maxDepth) }} мм)</div>
          <div>
            Базовая грань чертежа: <strong class="preview-cutout-ref">{{ refEdgeShortLabel(form.reference_edge) }}</strong>
          </div>
          <div>
            Фигур: <strong>{{ previewGeometry.shapes.length }}</strong>
            <template v-if="previewGeometry.gapMm != null">
              · между вырезами <strong>{{ tree.formatNumber(previewGeometry.gapMm) }} мм</strong>
            </template>
            <template v-if="form.position_mode === 'step_row' && Number(form.offset_mm) === 0 && Number(form.end_offset_mm) === 0">
              · <em>симметрично от центра</em>
            </template>
          </div>
          <label v-if="!isEditing" class="drilling-check">
            <input v-model="form.apply_immediately" type="checkbox" />
            <span>Сразу вырезать в SketchUp</span>
          </label>
          <div class="drilling-form-buttons">
            <button class="button button-primary button-xs" type="submit" :disabled="isBusy">
              {{ isEditing ? 'Сохранить изменения' : 'Добавить вырез' }}
            </button>
            <button class="button button-secondary button-xs" type="button" @click="closeForm">Отмена</button>
          </div>
        </div>
      </div>
    </form>

    <ul v-if="cutouts.length" class="drilling-list">
      <li
        v-for="(cutout, cIdx) in cutouts"
        :key="cutout.id"
        :data-object-id="cutout.id"
        class="drilling-item"
        :class="{ applied: cutout.applied, current: tree.selectedObjectId === cutout.id, 'is-editing': editingCutoutId === cutout.id }"
      >
        <div
          class="drilling-item-main"
          tabindex="0"
          title="Выбрать вырез в SketchUp"
          @click="tree.select(cutout.id)"
          @keydown="onCutoutKeydown($event, cIdx)"
        >
          <button
            class="icon-button drilling-expand-btn"
            type="button"
            :aria-expanded="!!openShapes[cutout.id]"
            title="Показать фигуры выреза"
            @click.stop="toggleShapesList(cutout.id)"
          >
            <span class="chevron" :class="{ open: !!openShapes[cutout.id] }" aria-hidden="true">▸</span>
          </button>
          <span class="face-badge" :class="cutout.face_number >= 5 ? 'flat' : 'edge'">
            {{ faceLabel(cutout.face_number) }}
          </span>
          <div class="drilling-item-info">
            <div class="drilling-item-title">
              <span>{{ cutout.name }}</span>
              <span
                class="ref-edge-badge cutout-ref-badge"
                :title="`Базовая грань чертежа: ${refEdgeShortLabel(cutout.reference_edge)}`"
              >
                от {{ refEdgeShortLabel(cutout.reference_edge) }}
              </span>
              <span class="drilling-status" :class="cutout.applied ? 'is-applied' : 'is-markup'">
                {{ cutout.applied ? 'Применено' : 'Разметка' }}
              </span>
              <span
                class="sync-bolt-icon"
                :class="{ active: tree.selecting === cutout.id }"
                title="Синхронизация выбора с SketchUp"
                aria-hidden="true"
              >
                <svg viewBox="0 0 16 16" width="13" height="13" fill="currentColor">
                  <path d="M9.5 1.5 3.5 9h4.2L6.5 14.5 12.5 7H8.3l1.2-5.5Z" />
                </svg>
              </span>
            </div>
            <div class="drilling-item-meta">
              Сквозной · оси от {{ faceAxisHint(cutout.face_number).uBase }}, {{ faceAxisHint(cutout.face_number).vBase }}
              · {{ cutout.shapes.length }} фиг.
            </div>
          </div>
          <div class="drilling-item-actions" @click.stop>
            <button
              class="edge-batch-btn"
              :class="{ 'is-active-edit': editingCutoutId === cutout.id }"
              type="button"
              :disabled="isBusy"
              title="Редактировать параметры выреза"
              aria-label="Редактировать вырез"
              @click="startEditCutout(cutout)"
            >
              ✎
            </button>
            <button
              class="button button-xs"
              :class="cutout.applied ? 'button-secondary' : 'button-primary'"
              type="button"
              :disabled="isBusy"
              :title="cutout.applied ? 'Убрать сквозной вырез из геометрии, оставить разметку' : 'Применить — вырезать сквозную форму в панели SketchUp'"
              @click="tree.applyCutout(cutout, !cutout.applied)"
            >
              {{ cutout.applied ? 'Сбросить' : 'Применить' }}
            </button>
            <button
              class="edge-batch-btn edge-batch-clear"
              type="button"
              :disabled="isBusy"
              title="Удалить вырез"
              aria-label="Удалить вырез"
              @click="tree.deleteCutout(cutout)"
            >
              ×
            </button>
          </div>
        </div>

        <div v-if="openShapes[cutout.id]" class="drilling-holes-box">
          <table class="holes-table">
            <thead>
              <tr>
                <th class="hole-sync-col" aria-label="Синхронизация"></th>
                <th>#</th>
                <th>Тип</th>
                <th>Параметры (сквозной)</th>
                <th class="hole-del-col"></th>
              </tr>
            </thead>
            <tbody>
              <tr
                v-for="(shape, sIdx) in cutout.shapes"
                :key="sIdx"
                :data-object-id="shapeSelectionId(cutout, sIdx)"
                class="hole-row"
                :class="{ current: tree.selectedObjectId === shapeSelectionId(cutout, sIdx) }"
                tabindex="0"
                title="Выбрать фигуру выреза в SketchUp"
                @click.stop="tree.select(shapeSelectionId(cutout, sIdx))"
                @keydown="onShapeKeydown($event, cutout, sIdx)"
              >
                <td class="hole-sync-col">
                  <span
                    class="sync-bolt-icon"
                    :class="{ active: tree.selecting === shapeSelectionId(cutout, sIdx) }"
                    title="Синхронизация выбора с SketchUp"
                    aria-hidden="true"
                  >
                    <svg viewBox="0 0 16 16" width="13" height="13" fill="currentColor">
                      <path d="M9.5 1.5 3.5 9h4.2L6.5 14.5 12.5 7H8.3l1.2-5.5Z" />
                    </svg>
                  </span>
                </td>
                <td>{{ sIdx + 1 }}</td>
                <template v-if="editingShapeKey === shapeSelectionId(cutout, sIdx)">
                  <td colspan="3" @click.stop>
                    <form class="add-hole-inline" @submit.prevent="submitEditSingleShape(cutout, sIdx)">
                      <select v-model="editShapeDraft.kind" class="text-input drilling-select" style="width: 106px">
                        <option value="rect">Прямоуг.</option>
                        <option value="fillet">Скругл.</option>
                        <option value="circle">Круг</option>
                      </select>
                      <template v-if="editShapeDraft.kind === 'fillet'">
                        <select v-model="editShapeDraft.corner" class="text-input drilling-select" style="width: 92px">
                          <option value="u0_v0">{{ cornerLabel('u0_v0', cutout.face_number) }}</option>
                          <option value="u1_v0">{{ cornerLabel('u1_v0', cutout.face_number) }}</option>
                          <option value="u0_v1">{{ cornerLabel('u0_v1', cutout.face_number) }}</option>
                          <option value="u1_v1">{{ cornerLabel('u1_v1', cutout.face_number) }}</option>
                        </select>
                        <input v-model.number="editShapeDraft.radius_mm" class="text-input drilling-input" type="number" step="1" min="1" placeholder="R" title="Радиус R, мм" />
                      </template>
                      <template v-else-if="editShapeDraft.kind === 'circle'">
                        <input v-model.number="editShapeDraft.u_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="U" title="Центр U, мм" />
                        <input v-model.number="editShapeDraft.v_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="V" title="Центр V, мм" />
                        <input v-model.number="editShapeDraft.radius_mm" class="text-input drilling-input" type="number" step="0.5" min="1" placeholder="R" title="Радиус R, мм" />
                      </template>
                      <template v-else>
                        <input v-model.number="editShapeDraft.u_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="U" title="U, мм" />
                        <input v-model.number="editShapeDraft.v_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="V" title="V, мм" />
                        <input v-model.number="editShapeDraft.width_u_mm" class="text-input drilling-input" type="number" step="0.5" min="1" placeholder="Ш(U)" title="Ширина по U, мм" />
                        <input v-model.number="editShapeDraft.height_v_mm" class="text-input drilling-input" type="number" step="0.5" min="1" placeholder="В(V)" title="Высота по V, мм" />
                        <input v-model.number="editShapeDraft.corner_radius_mm" class="text-input drilling-input" type="number" step="0.5" min="0" placeholder="r" title="Скругление углов, мм" />
                      </template>
                      <button class="button button-primary button-xs" type="submit" :disabled="isBusy">OK</button>
                      <button class="button button-secondary button-xs" type="button" @click="editingShapeKey = ''">×</button>
                    </form>
                  </td>
                </template>
                <template v-else>
                  <td>{{ shapeKindLabel(shape.kind) }}</td>
                  <td class="numeric">{{ shapeSummaryText(shape, cutout.face_number) }}</td>
                  <td class="hole-del-col">
                    <div class="shape-row-actions">
                      <button
                        class="edge-batch-btn"
                        type="button"
                        :disabled="isBusy"
                        title="Редактировать фигуру"
                        @click.stop="startEditSingleShape(cutout, sIdx)"
                      >
                        ✎
                      </button>
                      <button
                        class="edge-batch-btn edge-batch-clear"
                        type="button"
                        :disabled="isBusy"
                        title="Удалить фигуру"
                        @click.stop="removeSingleShape(cutout, sIdx)"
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
            <form v-if="addingShapeFor === cutout.id" class="add-hole-inline" @submit.prevent="submitSingleShape(cutout)">
              <select v-model="newShapeDraft.kind" class="text-input drilling-select" style="width: 112px">
                <option value="rect">Прямоуг.</option>
                <option value="fillet">Скругл.</option>
                <option value="circle">Круг</option>
              </select>
              <template v-if="newShapeDraft.kind === 'fillet'">
                <select v-model="newShapeDraft.corner" class="text-input drilling-select" style="width: 96px">
                  <option value="u0_v0">{{ cornerLabel('u0_v0', cutout.face_number) }}</option>
                  <option value="u1_v0">{{ cornerLabel('u1_v0', cutout.face_number) }}</option>
                  <option value="u0_v1">{{ cornerLabel('u0_v1', cutout.face_number) }}</option>
                  <option value="u1_v1">{{ cornerLabel('u1_v1', cutout.face_number) }}</option>
                </select>
                <input v-model.number="newShapeDraft.radius_mm" class="text-input drilling-input" type="number" step="1" min="1" placeholder="R" title="Радиус R, мм" />
              </template>
              <template v-else-if="newShapeDraft.kind === 'circle'">
                <input v-model.number="newShapeDraft.u_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="U" title="Центр U, мм" />
                <input v-model.number="newShapeDraft.v_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="V" title="Центр V, мм" />
                <input v-model.number="newShapeDraft.radius_mm" class="text-input drilling-input" type="number" step="0.5" min="1" placeholder="R" title="Радиус R, мм" />
              </template>
              <template v-else>
                <input v-model.number="newShapeDraft.u_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="U" title="U, мм" />
                <input v-model.number="newShapeDraft.v_mm" class="text-input drilling-input" type="number" step="0.5" placeholder="V" title="V, мм" />
                <input v-model.number="newShapeDraft.width_u_mm" class="text-input drilling-input" type="number" step="0.5" min="1" placeholder="Ш(U)" title="Ширина по U, мм" />
                <input v-model.number="newShapeDraft.height_v_mm" class="text-input drilling-input" type="number" step="0.5" min="1" placeholder="В(V)" title="Высота по V, мм" />
              </template>
              <button class="button button-primary button-xs" type="submit" :disabled="isBusy">OK</button>
              <button class="button button-secondary button-xs" type="button" @click="addingShapeFor = ''">×</button>
            </form>
            <button v-else class="button button-secondary button-xs" type="button" :disabled="isBusy" @click="startAddSingleShape(cutout)">
              + Фигура
            </button>
          </div>
        </div>
      </li>
    </ul>
    <p v-else-if="!showAddForm" class="drilling-empty">
      Вырезов для этой панели пока нет. Нажмите «+ Вырез», чтобы добавить скругления углов, прямоугольные пазы на краю или сквозные вырезы.
    </p>
  </div>
</template>
