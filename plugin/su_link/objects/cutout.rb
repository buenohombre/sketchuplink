require 'json'

module SketchupLink
  # Separate model dictionary storing Cutout definitions independently from Panel geometry.
  CUTOUTS_DICT_NAME = 'SketchupLinkCutouts'.freeze

  # Represents a through-cutout layout ("вырез": скругления углов, прямоугольные пазы/выпилы,
  # сквозные круглые вырезы) stored separately from Panel, referencing a Panel by panel_id,
  # a target numbered face (1..6) where the cutout drawing is placed, and an adjacent base
  # reference face (1..6) from which the drawing is anchored.
  class Cutout
    VALID_FACES = (1..6).freeze
    VALID_KINDS = %w[fillet rect circle].freeze
    VALID_CORNERS = %w[u0_v0 u1_v0 u0_v1 u1_v1].freeze

    attr_accessor :id, :panel_id, :name, :face_number, :reference_edge,
                  :preset, :applied, :position, :shapes

    def self.from_hash(data)
      raise ArgumentError, 'Cutout data must be a Hash.' unless data.is_a?(Hash)

      shapes_raw = data['shapes'] || data[:shapes] || []
      raise ArgumentError, 'Cutout shapes must be an Array.' unless shapes_raw.is_a?(Array)

      shapes = shapes_raw.map { |shape| normalize_shape(shape) }
      face_number = (data['face_number'] || data[:face_number]).to_i
      ref_raw = data.key?('reference_edge') ? data['reference_edge'] : data[:reference_edge]
      reference_edge = ref_raw.nil? ? PanelFace.adjacent_faces(face_number).first : ref_raw.to_i

      new(
        id: (data['id'] || data[:id]).to_s,
        panel_id: (data['panel_id'] || data[:panel_id]).to_s,
        name: (data['name'] || data[:name] || 'Вырез').to_s,
        face_number: face_number,
        reference_edge: reference_edge,
        preset: (data['preset'] || data[:preset] || 'custom').to_s,
        applied: !!(data.key?('applied') ? data['applied'] : data[:applied]),
        position: (data['position'] || data[:position] || 0).to_i,
        shapes: shapes
      )
    end

    def self.load_all_from_model(model)
      return [] unless model

      dict = model.attribute_dictionary(CUTOUTS_DICT_NAME, false)
      return [] unless dict

      result = []
      dict.each_pair do |_key, json|
        next unless json.is_a?(String)

        parsed = JSON.parse(json)
        result << from_hash(parsed)
      rescue StandardError => error
        puts "SketchUp Link could not restore cutout: #{error.class}: #{error.message}"
      end
      result.sort_by { |c| [c.position, c.id] }
    end

    def self.save_to_model(model, cutout)
      return unless model

      model.set_attribute(CUTOUTS_DICT_NAME, cutout.id, JSON.generate(cutout.to_h))
    end

    def self.delete_from_model(model, cutout_id)
      return unless model

      dict = model.attribute_dictionary(CUTOUTS_DICT_NAME, false)
      dict&.delete_key(cutout_id)
    end

    def self.normalize_shape(raw)
      raise ArgumentError, 'Each cutout shape must be a Hash.' unless raw.is_a?(Hash)

      kind = (raw['kind'] || raw[:kind]).to_s.strip.downcase
      unless VALID_KINDS.include?(kind)
        raise ArgumentError, "Unsupported cutout shape kind: #{kind.inspect}. Expected fillet, rect or circle."
      end

      case kind
      when 'fillet'
        corner = (raw['corner'] || raw[:corner]).to_s.strip.downcase
        unless VALID_CORNERS.include?(corner)
          raise ArgumentError, "fillet corner must be one of #{VALID_CORNERS.join(', ')}."
        end
        radius = positive_number!(raw['radius_mm'] || raw[:radius_mm], 'shape.radius_mm')
        segs_raw = raw.key?('segments') ? raw['segments'] : raw[:segments]
        segs = segs_raw.nil? ? 16 : [[segs_raw.to_i, 4].max, 64].min
        { kind: 'fillet', corner: corner, radius_mm: radius, segments: segs }
      when 'rect'
        u = finite_number!(raw['u_mm'] || raw[:u_mm], 'shape.u_mm')
        v = finite_number!(raw['v_mm'] || raw[:v_mm], 'shape.v_mm')
        wu = positive_number!(raw['width_u_mm'] || raw[:width_u_mm], 'shape.width_u_mm')
        hv = positive_number!(raw['height_v_mm'] || raw[:height_v_mm], 'shape.height_v_mm')
        cr_raw = raw.key?('corner_radius_mm') ? raw['corner_radius_mm'] : raw[:corner_radius_mm]
        cr = cr_raw.nil? ? nil : finite_number!(cr_raw, 'shape.corner_radius_mm')
        result = { kind: 'rect', u_mm: u, v_mm: v, width_u_mm: wu, height_v_mm: hv }
        result[:corner_radius_mm] = cr if cr && cr > 0
        result
      when 'circle'
        u = finite_number!(raw['u_mm'] || raw[:u_mm], 'shape.u_mm')
        v = finite_number!(raw['v_mm'] || raw[:v_mm], 'shape.v_mm')
        radius = positive_number!(raw['radius_mm'] || raw[:radius_mm], 'shape.radius_mm')
        segs_raw = raw.key?('segments') ? raw['segments'] : raw[:segments]
        segs = segs_raw.nil? ? 32 : [[segs_raw.to_i, 8].max, 64].min
        { kind: 'circle', u_mm: u, v_mm: v, radius_mm: radius, segments: segs }
      end
    end

    def self.finite_number!(value, label)
      unless value.is_a?(Numeric) && !value.is_a?(Complex) && value.finite?
        raise ArgumentError, "#{label} must be a finite number."
      end

      value.to_f.round(4)
    end

    def self.positive_number!(value, label)
      num = finite_number!(value, label)
      raise ArgumentError, "#{label} must be positive." unless num > 0

      num
    end

    def initialize(id:, panel_id:, face_number:, reference_edge:, name: 'Вырез', preset: 'custom',
                   applied: false, position: 0, shapes: [])
      raise ArgumentError, 'Cutout id is required.' if id.nil? || id.empty?
      raise ArgumentError, 'Cutout panel_id is required.' if panel_id.nil? || panel_id.empty?
      unless VALID_FACES.include?(face_number)
        raise ArgumentError, "face_number must be between 1 and 6 (got #{face_number.inspect})."
      end
      unless PanelFace.adjacent?(face_number, reference_edge)
        raise ArgumentError, "reference_edge (#{reference_edge}) must be adjacent to face #{face_number}."
      end

      @id = id
      @panel_id = panel_id
      @name = name
      @face_number = face_number
      @reference_edge = reference_edge.to_i
      @preset = preset
      @applied = !!applied
      @position = position.to_i
      @shapes = shapes
    end

    # Reference to the Panel object for which this cutout was made.
    def panel
      obj = SketchupLink.object_registry.find(@panel_id)
      obj if obj.is_a?(Panel)
    end

    def apply!(model = Sketchup.active_model)
      set_applied!(true, model)
    end

    def unapply!(model = Sketchup.active_model)
      set_applied!(false, model)
    end

    def set_applied!(value, model = Sketchup.active_model)
      @applied = !!value
      target_panel = panel
      EditContext.with_panel_closed(model, target_panel) do
        model.start_operation(@applied ? "Apply cutout #{@name}" : "Unapply cutout #{@name}", true)
        begin
          Cutout.save_to_model(model, self)
          target_panel&.rebuild_geometry(model)
          model.commit_operation
        rescue StandardError
          model.abort_operation
          raise
        end
      end
    end

    def to_h
      {
        id: @id,
        panel_id: @panel_id,
        name: @name,
        face_number: @face_number,
        reference_edge: @reference_edge,
        preset: @preset,
        applied: @applied,
        position: @position,
        shapes: @shapes
      }
    end
  end
end
