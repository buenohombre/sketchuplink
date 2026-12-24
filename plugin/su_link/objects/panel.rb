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

    attr_accessor :width_mm, :height_mm, :thickness_mm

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
        container_id: container_id,
        create_geometry: false
      )
      panel.bind_entity(group)
      panel
    end

    # The PanelContainer (container_id) must be registered before the panel geometry is created.
    def initialize(id:, x_mm:, y_mm:, z_mm:, width_mm:, height_mm:, thickness_mm:, container_id: nil, create_geometry: true)
      super(id: id, container_id: container_id)
      # Used only until the group exists; afterwards the transformation is the position.
      @x_mm = x_mm
      @y_mm = y_mm
      @z_mm = z_mm
      @width_mm = width_mm
      @height_mm = height_mm
      @thickness_mm = thickness_mm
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
      allowed = POSITION_PROPERTIES + SIZE_PROPERTIES
      unknown = properties.keys - allowed
      raise ArgumentError, "Unsupported properties: #{unknown.join(', ')}." unless unknown.empty?

      position = properties.select { |name, _value| POSITION_PROPERTIES.include?(name) }
      size = properties.select { |name, _value| SIZE_PROPERTIES.include?(name) }
      previous_size = [@width_mm, @height_mm, @thickness_mm]

      model = Sketchup.active_model
      model.start_operation("Update #{@id}", true)
      begin
        size.each { |name, value| public_send("#{name}=", value) }
        group = entity(model)
        if group
          move_to(group, position) unless position.empty?
          build_geometry(group) unless size.empty?
          save_attributes(group)
        else
          position.each { |name, value| instance_variable_set("@#{name}", value) }
          create_group(model, position_transformation)
        end
        model.commit_operation
      rescue StandardError
        model.abort_operation
        @width_mm, @height_mm, @thickness_mm = previous_size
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
    # The six faces are added explicitly instead of pushpull: SketchUp reverses faces
    # created on the ground plane, so the pushpull direction is not predictable.
    def build_geometry(group)
      entities = group.entities
      entities.clear!

      w = width_mm.mm
      h = height_mm.mm
      t = thickness_mm.mm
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

      color = PanelColor.to_sketchup(parent_container&.color)
      faces.each { |face| face.material = color }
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
