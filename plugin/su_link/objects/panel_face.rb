module SketchupLink
  # Represents one of the 6 canonical numbered faces (1..6) of a Panel.
  #
  # Faces 1..4 are edges (торцы) and may carry edge banding (edge_mm):
  #   1: Ш1 (-Y), u = X (0..W), v = Z (0..T), depth along +Y (H)
  #   2: Ш2 (+Y), u = X (0..W), v = Z (0..T), depth along -Y (H)
  #   3: В1 (-X), u = Y (0..H), v = Z (0..T), depth along +X (W)
  #   4: В2 (+X), u = Y (0..H), v = Z (0..T), depth along -X (W)
  # Faces 5..6 are flat faces (пласти) and never carry edge banding:
  #   5: Верх (+Z), u = X (0..W), v = Y (0..H), depth along -Z (T)
  #   6: Низ  (-Z), u = X (0..W), v = Y (0..H), depth along +Z (T)
  class PanelFace
    MIN_EDGE_MM = 0.1
    MAX_EDGE_MM = 50.0

    W1 = 1
    W2 = 2
    H1 = 3
    H2 = 4
    TOP = 5
    BOTTOM = 6

    EDGE_NUMBERS = [W1, W2, H1, H2].freeze
    FLAT_NUMBERS = [TOP, BOTTOM].freeze
    ALL_NUMBERS = (EDGE_NUMBERS + FLAT_NUMBERS).freeze
    DEFAULT_BASE_NUMBERS = [W1, H1, BOTTOM].freeze
    OPPOSITE_FACES = {
      W1 => W2, W2 => W1,
      H1 => H2, H2 => H1,
      TOP => BOTTOM, BOTTOM => TOP
    }.freeze

    DEFINITIONS = {
      W1 => { number: W1, code: 'Ш1', label: 'Торец Ш1 (-Y)', kind: 'edge', normal: [0, -1, 0] }.freeze,
      W2 => { number: W2, code: 'Ш2', label: 'Торец Ш2 (+Y)', kind: 'edge', normal: [0, 1, 0] }.freeze,
      H1 => { number: H1, code: 'В1', label: 'Торец В1 (-X)', kind: 'edge', normal: [-1, 0, 0] }.freeze,
      H2 => { number: H2, code: 'В2', label: 'Торец В2 (+X)', kind: 'edge', normal: [1, 0, 0] }.freeze,
      TOP => { number: TOP, code: 'Верх', label: 'Верхняя пласть (+Z)', kind: 'face', normal: [0, 0, 1] }.freeze,
      BOTTOM => { number: BOTTOM, code: 'Низ', label: 'Нижняя пласть (-Z)', kind: 'face', normal: [0, 0, -1] }.freeze
    }.freeze

    def self.definition(face_number)
      DEFINITIONS.fetch(face_number.to_i) do
        raise ArgumentError, "Invalid panel face number: #{face_number.inspect}. Expected 1..6."
      end
    end

    def self.opposite_face(face_number)
      OPPOSITE_FACES.fetch(face_number.to_i) do
        raise ArgumentError, "Invalid panel face number: #{face_number.inspect}. Expected 1..6."
      end
    end

    def self.adjacent_faces(face_number)
      num = face_number.to_i
      definition(num)
      case num
      when TOP, BOTTOM then [W1, W2, H1, H2]
      when W1, W2 then [H1, H2, TOP, BOTTOM]
      when H1, H2 then [W1, W2, TOP, BOTTOM]
      end
    end

    def self.adjacent?(face_number, candidate_base_face)
      adjacent_faces(face_number).include?(candidate_base_face.to_i)
    rescue ArgumentError
      false
    end

    def self.edge_number?(face_number)
      EDGE_NUMBERS.include?(face_number.to_i)
    end

    def self.normalize_edge(value, face_number)
      return nil if value.nil?

      unless edge_number?(face_number)
        raise ArgumentError, "Face #{face_number} is a flat face and cannot have edge banding."
      end

      unless value.is_a?(Numeric) && !value.is_a?(Complex) && value.finite? &&
             value >= MIN_EDGE_MM && value <= MAX_EDGE_MM
        raise ArgumentError,
              "Face #{face_number}: edge_mm must be between #{MIN_EDGE_MM} and #{MAX_EDGE_MM} mm."
      end

      value.to_f.round(2)
    end

    attr_reader :panel, :number, :code, :label, :kind, :normal, :edge_mm
    attr_accessor :is_base

    def initialize(panel:, number:, edge_mm: nil, is_base: nil)
      info = self.class.definition(number)
      @panel = panel
      @number = info[:number]
      @code = info[:code]
      @label = info[:label]
      @kind = info[:kind]
      @normal = info[:normal]
      self.edge_mm = edge_mm
      @is_base = is_base.nil? ? DEFAULT_BASE_NUMBERS.include?(@number) : !!is_base
    end

    def edge?
      @kind == 'edge'
    end

    def flat?
      @kind == 'face'
    end

    def edge_mm=(value)
      @edge_mm = self.class.normalize_edge(value, @number)
    end

    # Returns [u_max_mm, v_max_mm, max_depth_mm] for this face.
    def dimensions_mm
      case @number
      when W1, W2 then [@panel.width_mm.to_f, @panel.thickness_mm.to_f, @panel.height_mm.to_f]
      when H1, H2 then [@panel.height_mm.to_f, @panel.thickness_mm.to_f, @panel.width_mm.to_f]
      when TOP, BOTTOM then [@panel.width_mm.to_f, @panel.height_mm.to_f, @panel.thickness_mm.to_f]
      end
    end

    # Outward unit normal vector of this face in panel local coordinates.
    def outward_normal
      Geom::Vector3d.new(*@normal)
    end

    # Unit vectors [u_vec, v_vec] spanning the 2D coordinate system of this face,
    # oriented away from the panel's active base faces.
    def axes_3d
      u_sign = @panel.base_face_for_width == H2 ? -1 : 1
      v_sign = @panel.base_face_for_height == W2 ? -1 : 1
      t_sign = @panel.base_face_for_thickness == TOP ? -1 : 1
      case @number
      when W1, W2 then [Geom::Vector3d.new(u_sign, 0, 0), Geom::Vector3d.new(0, 0, t_sign)]
      when H1, H2 then [Geom::Vector3d.new(0, v_sign, 0), Geom::Vector3d.new(0, 0, t_sign)]
      when TOP, BOTTOM then [Geom::Vector3d.new(u_sign, 0, 0), Geom::Vector3d.new(0, v_sign, 0)]
      end
    end

    # Returns [u_base_face_number, v_base_face_number] — the panel's active base faces
    # where U = 0 and V = 0 on this face.
    def axis_base_faces
      case @number
      when W1, W2 then [@panel.base_face_for_width, @panel.base_face_for_thickness]
      when H1, H2 then [@panel.base_face_for_height, @panel.base_face_for_thickness]
      when TOP, BOTTOM then [@panel.base_face_for_width, @panel.base_face_for_height]
      end
    end

    # Maps 2D base-relative coordinates (u_mm, v_mm) on this face to a 3D Point3d in panel
    # local coordinates, optionally offset outward along the face normal by outward_offset_mm.
    def point_3d(u_mm, v_mm, outward_offset_mm = 0.0)
      off = outward_offset_mm.to_f
      w = @panel.width_mm.to_f
      h = @panel.height_mm.to_f
      t = @panel.thickness_mm.to_f
      flip_w = @panel.base_face_for_width == H2
      flip_h = @panel.base_face_for_height == W2
      flip_t = @panel.base_face_for_thickness == TOP

      case @number
      when W1
        x = flip_w ? (w - u_mm.to_f) : u_mm.to_f
        z = flip_t ? (t - v_mm.to_f) : v_mm.to_f
        Geom::Point3d.new(x.mm, (-off).mm, z.mm)
      when W2
        x = flip_w ? (w - u_mm.to_f) : u_mm.to_f
        z = flip_t ? (t - v_mm.to_f) : v_mm.to_f
        Geom::Point3d.new(x.mm, (h + off).mm, z.mm)
      when H1
        y = flip_h ? (h - u_mm.to_f) : u_mm.to_f
        z = flip_t ? (t - v_mm.to_f) : v_mm.to_f
        Geom::Point3d.new((-off).mm, y.mm, z.mm)
      when H2
        y = flip_h ? (h - u_mm.to_f) : u_mm.to_f
        z = flip_t ? (t - v_mm.to_f) : v_mm.to_f
        Geom::Point3d.new((w + off).mm, y.mm, z.mm)
      when TOP
        x = flip_w ? (w - u_mm.to_f) : u_mm.to_f
        y = flip_h ? (h - v_mm.to_f) : v_mm.to_f
        Geom::Point3d.new(x.mm, y.mm, (t + off).mm)
      when BOTTOM
        x = flip_w ? (w - u_mm.to_f) : u_mm.to_f
        y = flip_h ? (h - v_mm.to_f) : v_mm.to_f
        Geom::Point3d.new(x.mm, y.mm, (-off).mm)
      end
    end

    def to_h
      {
        number: @number,
        code: @code,
        label: @label,
        kind: @kind,
        edge_mm: @edge_mm,
        is_base: @is_base
      }
    end
  end
end
