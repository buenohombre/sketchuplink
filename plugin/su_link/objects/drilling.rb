require 'json'

module SketchupLink
  # Separate model dictionary storing Drilling definitions independently from Panel geometry.
  DRILLINGS_DICT_NAME = 'SketchupLinkDrillings'.freeze

  # Represents a drilling layout ("присадка") stored separately from Panel, referencing a
  # Panel by panel_id and a specific numbered face (1..6) of that panel.
  #
  # Holes are stored in functional form: 2D center coordinates (u_mm, v_mm) on the target
  # face, diameter_mm, and depth_mm. A marking line (start_u_mm, start_v_mm -> end_u_mm,
  # end_v_mm) defines the line along which drilling is performed.
  class Drilling
    VALID_FACES = (1..6).freeze

    attr_accessor :id, :panel_id, :name, :face_number, :reference_edge, :edge_offset_mm,
                  :preset, :applied, :position, :line, :holes

    def self.from_hash(data)
      raise ArgumentError, 'Drilling data must be a Hash.' unless data.is_a?(Hash)

      line_raw = data['line'] || data[:line]
      line = normalize_line(line_raw)
      holes_raw = data['holes'] || data[:holes] || []
      raise ArgumentError, 'Drilling holes must be an Array.' unless holes_raw.is_a?(Array)

      holes = holes_raw.map { |hole| normalize_hole(hole) }
      ref_raw = data.key?('reference_edge') ? data['reference_edge'] : data[:reference_edge]
      offset_raw = data.key?('edge_offset_mm') ? data['edge_offset_mm'] : data[:edge_offset_mm]

      new(
        id: (data['id'] || data[:id]).to_s,
        panel_id: (data['panel_id'] || data[:panel_id]).to_s,
        name: (data['name'] || data[:name] || 'Присадка').to_s,
        face_number: (data['face_number'] || data[:face_number]).to_i,
        reference_edge: ref_raw.nil? ? nil : ref_raw.to_i,
        edge_offset_mm: offset_raw.nil? ? nil : finite_number!(offset_raw, 'edge_offset_mm'),
        preset: (data['preset'] || data[:preset] || 'custom').to_s,
        applied: !!(data.key?('applied') ? data['applied'] : data[:applied]),
        position: (data['position'] || data[:position] || 0).to_i,
        line: line,
        holes: holes
      )
    end

    def self.load_all_from_model(model)
      return [] unless model

      dict = model.attribute_dictionary(DRILLINGS_DICT_NAME, false)
      return [] unless dict

      result = []
      dict.each_pair do |_key, json|
        next unless json.is_a?(String)

        parsed = JSON.parse(json)
        result << from_hash(parsed)
      rescue StandardError => error
        puts "SketchUp Link could not restore drilling: #{error.class}: #{error.message}"
      end
      result.sort_by { |d| [d.position, d.id] }
    end

    def self.save_to_model(model, drilling)
      return unless model

      model.set_attribute(DRILLINGS_DICT_NAME, drilling.id, JSON.generate(drilling.to_h))
    end

    def self.delete_from_model(model, drilling_id)
      return unless model

      dict = model.attribute_dictionary(DRILLINGS_DICT_NAME, false)
      dict&.delete_key(drilling_id)
    end

    def self.normalize_line(raw)
      return nil if raw.nil?
      raise ArgumentError, 'Drilling line must be a Hash.' unless raw.is_a?(Hash)

      {
        start_u_mm: finite_number!(raw['start_u_mm'] || raw[:start_u_mm], 'line.start_u_mm'),
        start_v_mm: finite_number!(raw['start_v_mm'] || raw[:start_v_mm], 'line.start_v_mm'),
        end_u_mm: finite_number!(raw['end_u_mm'] || raw[:end_u_mm], 'line.end_u_mm'),
        end_v_mm: finite_number!(raw['end_v_mm'] || raw[:end_v_mm], 'line.end_v_mm')
      }
    end

    def self.normalize_hole(raw)
      raise ArgumentError, 'Each hole must be a Hash.' unless raw.is_a?(Hash)

      diameter = positive_number!(raw['diameter_mm'] || raw[:diameter_mm], 'hole.diameter_mm')
      depth = positive_number!(raw['depth_mm'] || raw[:depth_mm], 'hole.depth_mm')
      {
        u_mm: finite_number!(raw['u_mm'] || raw[:u_mm], 'hole.u_mm'),
        v_mm: finite_number!(raw['v_mm'] || raw[:v_mm], 'hole.v_mm'),
        diameter_mm: diameter,
        depth_mm: depth,
        kind: (raw['kind'] || raw[:kind] || 'custom').to_s
      }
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

    def initialize(id:, panel_id:, face_number:, name: 'Присадка', preset: 'custom',
                   reference_edge: nil, edge_offset_mm: nil,
                   applied: false, position: 0, line: nil, holes: [])
      raise ArgumentError, 'Drilling id is required.' if id.nil? || id.empty?
      raise ArgumentError, 'Drilling panel_id is required.' if panel_id.nil? || panel_id.empty?
      unless VALID_FACES.include?(face_number)
        raise ArgumentError, "face_number must be between 1 and 6 (got #{face_number.inspect})."
      end
      if !reference_edge.nil? && !(1..4).include?(reference_edge.to_i)
        raise ArgumentError, "reference_edge must be between 1 and 4 (got #{reference_edge.inspect})."
      end

      @id = id
      @panel_id = panel_id
      @name = name
      @face_number = face_number
      @reference_edge = reference_edge.nil? ? nil : reference_edge.to_i
      @edge_offset_mm = edge_offset_mm.nil? ? nil : edge_offset_mm.to_f.round(4)
      @preset = preset
      @applied = !!applied
      @position = position.to_i
      @line = line
      @holes = holes
    end

    # Reference to the Panel object for which this drilling was made.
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
        model.start_operation(@applied ? "Apply drilling #{@name}" : "Unapply drilling #{@name}", true)
        begin
          Drilling.save_to_model(model, self)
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
        edge_offset_mm: @edge_offset_mm,
        preset: @preset,
        applied: @applied,
        position: @position,
        line: @line,
        holes: @holes
      }
    end
  end
end
