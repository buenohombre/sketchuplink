require_relative 'base_object'

module SketchupLink
  # Ruby wrapper of a panel (Data Mapper): the SketchUp group with its AttributeDictionary
  # is the stored state, this object is a convenient view of it.
  #
  # Geometry is always built from the local origin [0, 0, 0]. The position is the group
  # transformation, so the user can move and rotate a panel with the standard SketchUp
  # tools and the plugin still reports real coordinates (transformation.origin).
  # Coordinates are relative to the parent: the model root or the PanelContainer group.
  class Panel < BaseObject
    POSITION_PROPERTIES = %w[x_mm y_mm z_mm].freeze
    SIZE_PROPERTIES = %w[width_mm height_mm thickness_mm].freeze
    EDGE_PROPERTIES = %w[edge_front_mm edge_back_mm edge_left_mm edge_right_mm].freeze
    MIN_EDGE_MM = 0.1
    MAX_EDGE_MM = 50.0
    ROTATION_AXES = {
      'x' => Geom::Vector3d.new(1, 0, 0),
      'y' => Geom::Vector3d.new(0, 1, 0),
      'z' => Geom::Vector3d.new(0, 0, 1)
    }.freeze

    attr_accessor :width_mm, :height_mm, :thickness_mm,
                  :edge_front_mm, :edge_back_mm, :edge_left_mm, :edge_right_mm

    # Restores a Ruby object from an existing group without recreating geometry.
    def self.from_entity(group, id:, container_id:)
      width_mm = group.get_attribute(DICT_NAME, 'width_mm')
      height_mm = group.get_attribute(DICT_NAME, 'height_mm')
      thickness_mm = group.get_attribute(DICT_NAME, 'thickness_mm')
      return nil unless width_mm && height_mm && thickness_mm

      panel = new(
        id: id,
        x_mm: 0,
        y_mm: 0,
        z_mm: 0,
        width_mm: width_mm,
        height_mm: height_mm,
        thickness_mm: thickness_mm,
        edge_front_mm: group.get_attribute(DICT_NAME, 'edge_front_mm'),
        edge_back_mm: group.get_attribute(DICT_NAME, 'edge_back_mm'),
        edge_left_mm: group.get_attribute(DICT_NAME, 'edge_left_mm'),
        edge_right_mm: group.get_attribute(DICT_NAME, 'edge_right_mm'),
        container_id: container_id,
        create_geometry: false
      )
      panel.bind_entity(group)
      panel
    end

    # The PanelContainer (container_id) must be registered before the panel geometry is created.
    def initialize(id:, x_mm:, y_mm:, z_mm:, width_mm:, height_mm:, thickness_mm:,
                   edge_front_mm: nil, edge_back_mm: nil, edge_left_mm: nil, edge_right_mm: nil,
                   container_id: nil, create_geometry: true)
      super(id: id, container_id: container_id)
      # Used only until the group exists; afterwards the transformation is the position.
      @x_mm = x_mm
      @y_mm = y_mm
      @z_mm = z_mm
      @width_mm = width_mm
      @height_mm = height_mm
      @thickness_mm = thickness_mm
      @edge_front_mm = normalize_edge(edge_front_mm)
      @edge_back_mm = normalize_edge(edge_back_mm)
      @edge_left_mm = normalize_edge(edge_left_mm)
      @edge_right_mm = normalize_edge(edge_right_mm)
      validate_edges!
      sync_geometry if create_geometry
    end

    def object_type
      'Panel'
    end

    def x_mm
      position_mm[0]
    end

    def y_mm
      position_mm[1]
    end

    def z_mm
      position_mm[2]
    end

    def position_mm
      group = entity
      return [@x_mm, @y_mm, @z_mm] unless group

      origin = group.transformation.origin
      [origin.x, origin.y, origin.z].map { |value| value.to_mm.round(6) }
    end

    def save_attributes(group)
      super
      group.set_attribute(DICT_NAME, 'width_mm', @width_mm)
      group.set_attribute(DICT_NAME, 'height_mm', @height_mm)
      group.set_attribute(DICT_NAME, 'thickness_mm', @thickness_mm)
      save_edge_attribute(group, 'edge_front_mm', @edge_front_mm)
      save_edge_attribute(group, 'edge_back_mm', @edge_back_mm)
      save_edge_attribute(group, 'edge_left_mm', @edge_left_mm)
      save_edge_attribute(group, 'edge_right_mm', @edge_right_mm)
    end

    # Creates the group. Pass false to run inside an operation started by the caller.
    # Without a transformation the panel is placed at x_mm/y_mm/z_mm without rotation.
    def sync_geometry(start_operation = true, transformation: nil)
      model = Sketchup.active_model
      model.start_operation("Create #{@id}", true) if start_operation

      begin
        create_group(model, transformation || position_transformation)
        model.commit_operation if start_operation
      rescue StandardError
        model.abort_operation if start_operation
        raise
      end
    end

    # Moves the panel into a PanelContainer (nil: to the model root). SketchUp cannot move
    # a group between contexts, so a new group is created there with the same world
    # placement and the old one is erased.
    def reparent(target, start_operation: true)
      model = Sketchup.active_model
      validate_target_container!(target, model) if target
      state = placement_state

      model.start_operation("Move #{@id}", true) if start_operation
      begin
        world = entity(model) ? world_transformation(model) : position_transformation
        erase_entity(model)
        @container_id = target&.id
        create_group(model, parent_world_transformation(model).inverse * world)
        model.commit_operation if start_operation
      rescue StandardError
        model.abort_operation if start_operation
        restore_placement_state(state)
        raise
      end
    end

    # Rebuilds geometry inside the existing group; the group, its transformation and its
    # attributes are kept. Must be called inside an operation.
    def rebuild_geometry(model = Sketchup.active_model)
      group = entity(model)
      if group
        build_geometry(group)
        save_attributes(group)
      else
        create_group(model, position_transformation)
      end
    end

    def replace_geometry
      model = Sketchup.active_model
      model.start_operation("Update #{@id}", true)
      begin
        rebuild_geometry(model)
        model.commit_operation
      rescue StandardError
        model.abort_operation
        raise
      end
    end

    def erase(start_operation: true)
      model = Sketchup.active_model
      model.start_operation("Delete #{@id}", true) if start_operation
      begin
        erase_entity(model)
        model.commit_operation if start_operation
      rescue StandardError
        model.abort_operation if start_operation
        raise
      end
    end

    def update_properties(properties)
      allowed = POSITION_PROPERTIES + SIZE_PROPERTIES + EDGE_PROPERTIES
      unknown = properties.keys - allowed
      raise ArgumentError, "Unsupported properties: #{unknown.join(', ')}." unless unknown.empty?

      position = properties.select { |name, _value| POSITION_PROPERTIES.include?(name) }
      size = properties.select { |name, _value| SIZE_PROPERTIES.include?(name) }
      edges = properties.select { |name, _value| EDGE_PROPERTIES.include?(name) }
      previous_size = [@width_mm, @height_mm, @thickness_mm]
      previous_edges = [@edge_front_mm, @edge_back_mm, @edge_left_mm, @edge_right_mm]

      model = Sketchup.active_model
      model.start_operation("Update #{@id}", true)
      begin
        size.each { |name, value| public_send("#{name}=", value) }
        edges.each { |name, value| public_send("#{name}=", normalize_edge(value)) }
        validate_edges!
        group = entity(model)
        if group
          move_to(group, position) unless position.empty?
          build_geometry(group) unless size.empty? && edges.empty?
          save_attributes(group)
        else
          position.each { |name, value| instance_variable_set("@#{name}", value) }
          create_group(model, position_transformation)
        end
        model.commit_operation
      rescue StandardError
        model.abort_operation
        @width_mm, @height_mm, @thickness_mm = previous_size
        @edge_front_mm, @edge_back_mm, @edge_left_mm, @edge_right_mm = previous_edges
        raise
      end
    end

    # Rotates the panel in place around its center along one of the parent container's
    # principal axes (x, y or z) by angle_deg degrees.
    def rotate(axis, angle_deg = 90)
      axis_vector = ROTATION_AXES[axis.to_s.downcase]
      raise ArgumentError, "Unsupported rotation axis: #{axis}. Expected x, y or z." unless axis_vector

      model = Sketchup.active_model
      group = entity(model)
      raise ArgumentError, "Panel #{@id} is not in the SketchUp model. Load the project first." unless group

      model.start_operation("Rotate #{@id}", true)
      begin
        local_center = Geom::Point3d.new(@width_mm.mm / 2.0, @height_mm.mm / 2.0, @thickness_mm.mm / 2.0)
        pivot = local_center.transform(group.transformation)
        rotation = Geom::Transformation.rotation(pivot, axis_vector, angle_deg.degrees)
        group.transformation = rotation * group.transformation
        model.commit_operation
      rescue StandardError
        model.abort_operation
        raise
      end
    end

    def to_h
      group = entity
      transformation = group.transformation if group
      origin = transformation ? transformation.origin.to_a.map(&:to_f) : nil
      x, y, z = position_mm

      super.merge(
        x_mm: x,
        y_mm: y,
        z_mm: z,
        width_mm: @width_mm,
        height_mm: @height_mm,
        thickness_mm: @thickness_mm,
        edge_front_mm: @edge_front_mm,
        edge_back_mm: @edge_back_mm,
        edge_left_mm: @edge_left_mm,
        edge_right_mm: @edge_right_mm,
        origin_inch: origin,
        transformation: transformation ? transformation.to_a.map(&:to_f) : nil
      )
    end

    private

    def create_group(model, transformation)
      group = parent_entities(model).add_group
      group.name = 'Panel'
      build_geometry(group)
      group.transformation = transformation
      save_attributes(group)
      bind_entity(group)
      group
    end

    # Builds the box [0, width] x [0, height] x [0, thickness] in local coordinates.
    # The outer dimensions always stay exact (finished part size); edge banding strips are
    # inset flush inside the box so furniture joints never shift when banding is toggled.
    def build_geometry(group)
      entities = group.entities
      entities.clear!

      w = width_mm.mm
      h = height_mm.mm
      t = thickness_mm.mm
      core_color = PanelColor.to_sketchup(parent_container&.color)

      ef = (@edge_front_mm || 0.0).mm
      eb = (@edge_back_mm || 0.0).mm
      el = (@edge_left_mm || 0.0).mm
      er = (@edge_right_mm || 0.0).mm

      if ef == 0 && eb == 0 && el == 0 && er == 0
        build_plain_box(entities, w, h, t, core_color)
      else
        build_banded_box(entities, w, h, t, ef, eb, el, er, core_color)
      end
    end

    def build_plain_box(entities, w, h, t, core_color)
      corners = [
        [0, 0, 0], [w, 0, 0], [w, h, 0], [0, h, 0], # bottom: 0..3
        [0, 0, t], [w, 0, t], [w, h, t], [0, h, t]  # top: 4..7
      ].map { |x, y, z| Geom::Point3d.new(x, y, z) }
      quads = [
        [0, 3, 2, 1], # bottom (-Z)
        [4, 5, 6, 7], # top    (+Z)
        [0, 1, 5, 4], # front  (-Y)
        [2, 3, 7, 6], # back   (+Y)
        [0, 4, 7, 3], # left   (-X)
        [1, 2, 6, 5]  # right  (+X)
      ]
      faces = quads.map do |indexes|
        face = entities.add_face(indexes.map { |index| corners[index] })
        raise 'Could not create a panel face.' unless face

        face
      end

      orient_outward(faces, Geom::Point3d.new(w / 2.0, h / 2.0, t / 2.0))
      faces.each { |face| face.material = core_color }
    end

    def build_banded_box(entities, w, h, t, ef, eb, el, er, core_color)
      xs = [0.0]
      xs << el if el > 0
      xs << (w - er) if er > 0
      xs << w

      ys = [0.0]
      ys << ef if ef > 0
      ys << (h - eb) if eb > 0
      ys << h

      face_materials = []

      # Bottom (-Z) and top (+Z) faces subdivided by edge-band strips.
      (0...(xs.length - 1)).each do |ix|
        x0 = xs[ix]
        x1 = xs[ix + 1]
        is_left = el > 0 && ix == 0
        is_right = er > 0 && ix == xs.length - 2

        (0...(ys.length - 1)).each do |iy|
          y0 = ys[iy]
          y1 = ys[iy + 1]
          is_front = ef > 0 && iy == 0
          is_back = eb > 0 && iy == ys.length - 2

          mat = strip_material(is_front, is_back, is_left, is_right, core_color)
          face_materials << [add_quad(entities, [[x0, y0, 0], [x0, y1, 0], [x1, y1, 0], [x1, y0, 0]]), mat]
          face_materials << [add_quad(entities, [[x0, y0, t], [x1, y0, t], [x1, y1, t], [x0, y1, t]]), mat]
        end
      end

      # Front (-Y) and back (+Y) side faces, sharing vertices with the X subdivisions.
      (0...(xs.length - 1)).each do |ix|
        x0 = xs[ix]
        x1 = xs[ix + 1]
        is_left = el > 0 && ix == 0
        is_right = er > 0 && ix == xs.length - 2

        front_mat = if ef > 0
                      edge_color(@edge_front_mm)
                    elsif is_left
                      edge_color(@edge_left_mm)
                    elsif is_right
                      edge_color(@edge_right_mm)
                    else
                      core_color
                    end
        back_mat = if eb > 0
                     edge_color(@edge_back_mm)
                   elsif is_left
                     edge_color(@edge_left_mm)
                   elsif is_right
                     edge_color(@edge_right_mm)
                   else
                     core_color
                   end

        face_materials << [add_quad(entities, [[x0, 0, 0], [x1, 0, 0], [x1, 0, t], [x0, 0, t]]), front_mat]
        face_materials << [add_quad(entities, [[x1, h, 0], [x0, h, 0], [x0, h, t], [x1, h, t]]), back_mat]
      end

      # Left (-X) and right (+X) side faces, sharing vertices with the Y subdivisions.
      (0...(ys.length - 1)).each do |iy|
        y0 = ys[iy]
        y1 = ys[iy + 1]
        is_front = ef > 0 && iy == 0
        is_back = eb > 0 && iy == ys.length - 2

        left_mat = if el > 0
                     edge_color(@edge_left_mm)
                   elsif is_front
                     edge_color(@edge_front_mm)
                   elsif is_back
                     edge_color(@edge_back_mm)
                   else
                     core_color
                   end
        right_mat = if er > 0
                      edge_color(@edge_right_mm)
                    elsif is_front
                      edge_color(@edge_front_mm)
                    elsif is_back
                      edge_color(@edge_back_mm)
                    else
                      core_color
                    end

        face_materials << [add_quad(entities, [[0, y1, 0], [0, y0, 0], [0, y0, t], [0, y1, t]]), left_mat]
        face_materials << [add_quad(entities, [[w, y0, 0], [w, y1, 0], [w, y1, t], [w, y0, t]]), right_mat]
      end

      orient_outward(face_materials.map(&:first), Geom::Point3d.new(w / 2.0, h / 2.0, t / 2.0))
      face_materials.each { |face, mat| face.material = mat }
    end

    def add_quad(entities, coords)
      face = entities.add_face(coords.map { |x, y, z| Geom::Point3d.new(x, y, z) })
      raise 'Could not create a panel face.' unless face

      face
    end

    def strip_material(is_front, is_back, is_left, is_right, core_color)
      thicknesses = []
      thicknesses << @edge_front_mm if is_front
      thicknesses << @edge_back_mm if is_back
      thicknesses << @edge_left_mm if is_left
      thicknesses << @edge_right_mm if is_right
      thicknesses.empty? ? core_color : edge_color(thicknesses.max)
    end

    # Distinct high-contrast colors by edge banding thickness (matching the WebUI palette):
    # <= 0.6 mm (0.4 mm): sky blue; <= 1.2 mm (1 mm): amber; > 1.2 mm (2 mm+): rose-red.
    def edge_color(thickness_mm)
      if thickness_mm <= 0.6
        Sketchup::Color.new(56, 189, 248)
      elsif thickness_mm <= 1.2
        Sketchup::Color.new(250, 204, 21)
      else
        Sketchup::Color.new(244, 63, 94)
      end
    end

    def save_edge_attribute(group, name, value)
      if value.nil?
        group.delete_attribute(DICT_NAME, name)
      else
        group.set_attribute(DICT_NAME, name, value)
      end
    end

    def normalize_edge(value)
      return nil if value.nil?
      unless value.is_a?(Numeric) && !value.is_a?(Complex) && value.finite? && value >= MIN_EDGE_MM && value <= MAX_EDGE_MM
        raise ArgumentError, "Edge banding thickness must be between #{MIN_EDGE_MM} and #{MAX_EDGE_MM} mm."
      end

      value.to_f.round(2)
    end

    def validate_edges!
      left_right = (@edge_left_mm || 0.0) + (@edge_right_mm || 0.0)
      front_back = (@edge_front_mm || 0.0) + (@edge_back_mm || 0.0)
      if left_right >= @width_mm
        raise ArgumentError, 'Combined left and right edge banding must be smaller than width_mm.'
      end
      if front_back >= @height_mm
        raise ArgumentError, 'Combined front and back edge banding must be smaller than height_mm.'
      end
    end

    # Reverses every face whose normal points into the panel: the normal must point
    # from the panel center to the face center.
    def orient_outward(faces, center)
      faces.each do |face|
        outward = face.bounds.center - center
        face.reverse! if face.normal.dot(outward) < 0
      end
    end

    def move_to(group, position)
      current = position_mm
      target = POSITION_PROPERTIES.each_with_index.map do |name, index|
        position.fetch(name, current[index])
      end
      vector = Geom::Vector3d.new(
        (target[0] - current[0]).mm,
        (target[1] - current[1]).mm,
        (target[2] - current[2]).mm
      )
      group.transform!(Geom::Transformation.translation(vector))
    end

    def position_transformation
      Geom::Transformation.new(Geom::Point3d.new(@x_mm.mm, @y_mm.mm, @z_mm.mm))
    end

  end
end
