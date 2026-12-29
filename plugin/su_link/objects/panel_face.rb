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

    def initialize(panel:, number:, edge_mm: nil)
      info = self.class.definition(number)
      @panel = panel
      @number = info[:number]
      @code = info[:code]
      @label = info[:label]
      @kind = info[:kind]
      @normal = info[:normal]
      self.edge_mm = edge_mm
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

    # Unit vectors [u_vec, v_vec] spanning the 2D coordinate system of this face.
    def axes_3d
      case @number
      when W1, W2 then [Geom::Vector3d.new(1, 0, 0), Geom::Vector3d.new(0, 0, 1)]
      when H1, H2 then [Geom::Vector3d.new(0, 1, 0), Geom::Vector3d.new(0, 0, 1)]
      when TOP, BOTTOM then [Geom::Vector3d.new(1, 0, 0), Geom::Vector3d.new(0, 1, 0)]
      end
    end

    # Maps 2D local coordinates (u_mm, v_mm) on this face to a 3D Point3d in panel
    # local coordinates, optionally offset outward along the face normal by outward_offset_mm.
    def point_3d(u_mm, v_mm, outward_offset_mm = 0.0)
      off = outward_offset_mm.to_f
      case @number
      when W1 then Geom::Point3d.new(u_mm.mm, (-off).mm, v_mm.mm)
      when W2 then Geom::Point3d.new(u_mm.mm, (@panel.height_mm + off).mm, v_mm.mm)
      when H1 then Geom::Point3d.new((-off).mm, u_mm.mm, v_mm.mm)
      when H2 then Geom::Point3d.new((@panel.width_mm + off).mm, u_mm.mm, v_mm.mm)
      when TOP then Geom::Point3d.new(u_mm.mm, v_mm.mm, (@panel.thickness_mm + off).mm)
      when BOTTOM then Geom::Point3d.new(u_mm.mm, v_mm.mm, (-off).mm)
      end
    end

    def to_h
      {
        number: @number,
        code: @code,
        label: @label,
        kind: @kind,
        edge_mm: @edge_mm
      }
    end
  end
end
