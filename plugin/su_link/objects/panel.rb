require_relative 'base_object'
require_relative 'panel_face'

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
    FACES_PROPERTY = 'faces'.freeze
    ROTATION_AXES = {
      'x' => Geom::Vector3d.new(1, 0, 0),
      'y' => Geom::Vector3d.new(0, 1, 0),
      'z' => Geom::Vector3d.new(0, 0, 1)
    }.freeze

    attr_accessor :width_mm, :height_mm, :thickness_mm
    attr_reader :faces

    # Restores a Ruby object from an existing group without recreating geometry.
    def self.from_entity(group, id:, container_id:)
      width_mm = group.get_attribute(DICT_NAME, 'width_mm')
      height_mm = group.get_attribute(DICT_NAME, 'height_mm')
      thickness_mm = group.get_attribute(DICT_NAME, 'thickness_mm')
      return nil unless width_mm && height_mm && thickness_mm

      raw_faces = group.get_attribute(DICT_NAME, 'faces')
      parsed_faces = raw_faces.is_a?(String) ? JSON.parse(raw_faces) : nil

      panel = new(
        id: id,
        x_mm: 0,
        y_mm: 0,
        z_mm: 0,
        width_mm: width_mm,
        height_mm: height_mm,
        thickness_mm: thickness_mm,
        faces: parsed_faces,
        container_id: container_id,
        create_geometry: false
      )
      panel.bind_entity(group)
      panel
    end

    # The PanelContainer (container_id) must be registered before the panel geometry is created.
    def initialize(id:, x_mm:, y_mm:, z_mm:, width_mm:, height_mm:, thickness_mm:,
                   faces: nil, container_id: nil, create_geometry: true)
      super(id: id, container_id: container_id)
      # Used only until the group exists; afterwards the transformation is the position.
      @x_mm = x_mm
      @y_mm = y_mm
      @z_mm = z_mm
      @width_mm = width_mm
      @height_mm = height_mm
      @thickness_mm = thickness_mm
      @faces = build_faces(faces)
      validate_edges!
      sync_geometry if create_geometry
    end

    def object_type
      'Panel'
    end

    # Returns the PanelFace object for face number 1..6.
    def face(face_number)
      @faces.fetch(face_number.to_i) do
        raise ArgumentError, "Invalid panel face number: #{face_number.inspect}. Expected 1..6."
      end
    end

    # Returns the 4 edge PanelFace objects (1: Ш1, 2: Ш2, 3: В1, 4: В2).
    def edge_faces
      PanelFace::EDGE_NUMBERS.map { |number| @faces[number] }
    end

    def edge_mm(face_number)
      face(face_number).edge_mm
    end

    # Drillings referencing this panel (stored separately in ObjectRegistry).
    def drillings
      SketchupLink.object_registry.drillings_for_panel(@id)
    end

    # Finds the SketchUp child markup group representing a specific Drilling on this panel.
    def drilling_group(drilling_id, model = Sketchup.active_model)
      group = entity(model)
      return nil unless group

      group.entities.grep(Sketchup::Group).find do |child|
        child.valid? && child.get_attribute(DICT_NAME, 'drilling_id') == drilling_id
      end
    end

    # Finds the SketchUp child markup group representing a single hole inside a Drilling.
    def hole_group(drilling_id, hole_index, model = Sketchup.active_model)
      d_group = drilling_group(drilling_id, model)
      return nil unless d_group

      target_index = hole_index.to_i
      d_group.entities.grep(Sketchup::Group).find do |child|
        child.valid? && child.get_attribute(DICT_NAME, 'hole_index') == target_index
      end
    end

    # Returns [u_max_mm, v_max_mm, max_depth_mm] for the numbered face (1..6).
    def face_dimensions_mm(face_number)
      face(face_number).dimensions_mm
    end

    # Outward unit normal vector of the numbered face (1..6) in panel local coordinates.
    def face_outward_normal(face_number)
      face(face_number).outward_normal
    end

    # Unit vectors [u_vec, v_vec] spanning the 2D coordinate system of face_number (1..6).
    def face_axes_3d(face_number)
      face(face_number).axes_3d
    end

    # Maps 2D local coordinates (u_mm, v_mm) on face_number (1..6) to a 3D Point3d in panel
    # local coordinates, optionally offset outward along the face normal by outward_offset_mm.
    def face_point_3d(face_number, u_mm, v_mm, outward_offset_mm = 0.0)
      face(face_number).point_3d(u_mm, v_mm, outward_offset_mm)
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
      group.set_attribute(DICT_NAME, 'faces', JSON.generate(@faces.values.map(&:to_h)))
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

      work = lambda do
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

      start_operation ? EditContext.with_panel_closed(model, self, &work) : work.call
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
      EditContext.with_panel_closed(model, self) do
        model.start_operation("Update #{@id}", true)
        begin
          rebuild_geometry(model)
          model.commit_operation
        rescue StandardError
          model.abort_operation
          raise
        end
      end
    end

    def erase(start_operation: true)
      model = Sketchup.active_model
      if start_operation
        group = entity(model)
        EditContext.exit_if_inside(model, group) if group
      end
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
      allowed = POSITION_PROPERTIES + SIZE_PROPERTIES + [FACES_PROPERTY]
      unknown = properties.keys - allowed
      raise ArgumentError, "Unsupported properties: #{unknown.join(', ')}." unless unknown.empty?

      position = properties.select { |name, _value| POSITION_PROPERTIES.include?(name) }
      size = properties.select { |name, _value| SIZE_PROPERTIES.include?(name) }
      has_faces = properties.key?(FACES_PROPERTY)
      previous_size = [@width_mm, @height_mm, @thickness_mm]
      previous_edges = snapshot_edges

      model = Sketchup.active_model
      EditContext.with_panel_closed(model, self) do
        model.start_operation("Update #{@id}", true)
        begin
          size.each { |name, value| public_send("#{name}=", value) }
          apply_faces_update!(properties[FACES_PROPERTY]) if has_faces
          validate_edges!
          group = entity(model)
          if group
            move_to(group, position) unless position.empty?
            build_geometry(group) unless size.empty? && !has_faces
            save_attributes(group)
          else
            position.each { |name, value| instance_variable_set("@#{name}", value) }
            create_group(model, position_transformation)
          end
          model.commit_operation
        rescue StandardError
          model.abort_operation
          @width_mm, @height_mm, @thickness_mm = previous_size
          restore_edges(previous_edges)
          raise
        end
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

      EditContext.with_panel_closed(model, self) do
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
        faces: @faces.values.map(&:to_h),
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
      EditContext.exit_if_inside(group.model, group)
      entities = group.entities
      entities.clear!

      w = width_mm.mm
      h = height_mm.mm
      t = thickness_mm.mm
      core_color = PanelColor.to_sketchup(parent_container&.color)

      e1 = (edge_mm(PanelFace::W1) || 0.0).mm
      e2 = (edge_mm(PanelFace::W2) || 0.0).mm
      e3 = (edge_mm(PanelFace::H1) || 0.0).mm
      e4 = (edge_mm(PanelFace::H2) || 0.0).mm

      if e1 == 0 && e2 == 0 && e3 == 0 && e4 == 0
        build_plain_box(entities, w, h, t, core_color)
      else
        build_banded_box(entities, w, h, t, e1, e2, e3, e4, core_color)
      end

      panel_drillings = drillings
      unless panel_drillings.empty?
        applied_drillings = panel_drillings.select(&:applied)
        apply_drilling_holes(entities, applied_drillings, bore_color(core_color)) unless applied_drillings.empty?
        build_drilling_markup(entities, panel_drillings)
      end
    end

    def bore_color(core_color)
      Sketchup::Color.new(
        (core_color.red * 0.68).round,
        (core_color.green * 0.68).round,
        (core_color.blue * 0.68).round
      )
    end

    # Cuts real 3D cylindrical holes into the panel solid for every applied Drilling.
    # Flat-face holes (5, 6) are cut first so edge holes (1..4) that meet a cam pocket
    # (e.g. Hettich Rastex 15 Ø8x34 meeting Ø15x13) terminate cleanly at the pocket wall.
    def apply_drilling_holes(entities, applied_drillings, inner_color)
      flat_holes = []
      edge_holes = []
      applied_drillings.each do |drilling|
        drilling.holes.each do |hole|
          if drilling.face_number == 5 || drilling.face_number == 6
            flat_holes << [drilling.face_number, hole]
          else
            edge_holes << [drilling.face_number, hole]
          end
        end
      end

      flat_cylinders = []
      flat_holes.each do |face_number, hole|
        cut_depth = cut_single_hole(entities, face_number, hole, inner_color, nil)
        next unless cut_depth && cut_depth > 0

        r = hole[:diameter_mm] / 2.0
        z_min = face_number == 5 ? (@thickness_mm - cut_depth) : 0.0
        z_max = face_number == 5 ? @thickness_mm.to_f : cut_depth
        flat_cylinders << {
          x_mm: hole[:u_mm],
          y_mm: hole[:v_mm],
          z_min_mm: z_min,
          z_max_mm: z_max,
          r_mm: r
        }
      end

      edge_holes.each do |face_number, hole|
        max_non_intersecting = max_edge_bore_before_pocket(face_number, hole, flat_cylinders)
        cut_single_hole(entities, face_number, hole, inner_color, max_non_intersecting)
      end
    end

    def max_edge_bore_before_pocket(face_number, hole, flat_cylinders)
      return nil if flat_cylinders.empty?

      r_edge = hole[:diameter_mm] / 2.0
      u = hole[:u_mm]
      v = hole[:v_mm]
      limit = nil

      flat_cylinders.each do |cyl|
        next if (v + r_edge) < cyl[:z_min_mm] - 0.1 || (v - r_edge) > cyl[:z_max_mm] + 0.1

        wall_dist = case face_number
                    when 1
                      next unless (u - cyl[:x_mm]).abs < (cyl[:r_mm] + r_edge)
                      cyl[:y_mm] - cyl[:r_mm]
                    when 2
                      next unless (u - cyl[:x_mm]).abs < (cyl[:r_mm] + r_edge)
                      (@height_mm - cyl[:y_mm]) - cyl[:r_mm]
                    when 3
                      next unless (u - cyl[:y_mm]).abs < (cyl[:r_mm] + r_edge)
                      cyl[:x_mm] - cyl[:r_mm]
                    when 4
                      next unless (u - cyl[:y_mm]).abs < (cyl[:r_mm] + r_edge)
                      (@width_mm - cyl[:x_mm]) - cyl[:r_mm]
                    end
        next unless wall_dist && wall_dist > 1.0

        candidate = wall_dist - 0.15
        limit = candidate if limit.nil? || candidate < limit
      end
      limit
    end

    def cut_single_hole(entities, face_number, hole, inner_color, pocket_limit_mm)
      u_max, v_max, max_depth = face_dimensions_mm(face_number)
      u = hole[:u_mm].to_f
      v = hole[:v_mm].to_f
      radius = hole[:diameter_mm].to_f / 2.0
      depth = [hole[:depth_mm].to_f, max_depth].min
      depth = [depth, pocket_limit_mm].min if pocket_limit_mm && pocket_limit_mm > 0.5
      return nil unless radius > 0.1 && depth > 0.1
      return nil if u <= radius + 0.05 || u >= (u_max - radius - 0.05)
      return nil if v <= radius + 0.05 || v >= (v_max - radius - 0.05)

      center = face_point_3d(face_number, u, v, 0.0)
      normal = face_outward_normal(face_number)
      radius_inch = radius.mm
      eps = 0.08.mm

      entities.add_circle(center, normal, radius_inch, 24)

      hole_faces = entities.grep(Sketchup::Face).select do |face|
        next false unless face.valid? && face.normal.parallel?(normal)
        next false unless center.distance_to_plane(face.plane) < 0.05.mm

        face.vertices.all? { |vertex| vertex.position.distance(center) <= radius_inch + eps }
      end
      return nil if hole_faces.empty?

      before_faces = entities.grep(Sketchup::Face)
      through = depth >= (max_depth - 0.05)
      effective_depth = through ? max_depth : depth

      hole_faces.each do |face|
        next unless face.valid?

        push_dist = face.normal.dot(normal) > 0 ? -effective_depth.mm : effective_depth.mm
        face.pushpull(push_dist)
      end

      (entities.grep(Sketchup::Face) - before_faces).each do |new_face|
        new_face.material = inner_color if new_face.valid?
      end
      effective_depth
    rescue StandardError => error
      puts "SketchUp Link could not cut hole on panel #{@id} face #{face_number}: #{error.message}"
      nil
    end

    # Draws non-destructive drilling lines, center crosshairs, construction points (for snapping),
    # and preview circles (for unapplied drillings) slightly proud of each face.
    # Each Drilling gets its own child group tagged with 'drilling_id' so it can be selected
    # individually in SketchUp and synchronized with the WebUI tree.
    def build_drilling_markup(entities, panel_drillings)
      offset_mm = 0.2

      panel_drillings.each do |drilling|
        markup = entities.add_group
        markup.name = drilling.name
        markup.set_attribute(DICT_NAME, 'markup', true)
        markup.set_attribute(DICT_NAME, 'drilling_id', drilling.id)
        m_entities = markup.entities

        face = drilling.face_number
        normal = face_outward_normal(face)
        u_vec, v_vec = face_axes_3d(face)

        if drilling.line
          line = drilling.line
          p1 = face_point_3d(face, line[:start_u_mm], line[:start_v_mm], offset_mm)
          p2 = face_point_3d(face, line[:end_u_mm], line[:end_v_mm], offset_mm)
          if p1.distance(p2) > 0.05.mm
            m_entities.add_line(p1, p2)
            dir = (p2 - p1)
            dir.length = 1.0
            perp = normal * dir
            if perp.length > 1e-6
              tick = (face == 5 || face == 6 ? 2.5 : 1.5).mm
              perp.length = tick
              m_entities.add_line(p1.offset(perp), p1.offset(perp.reverse))
              m_entities.add_line(p2.offset(perp), p2.offset(perp.reverse))
            end
          end
        end

        drilling.holes.each_with_index do |hole, hole_index|
          hole_grp = m_entities.add_group
          hole_grp.name = "Отверстие ##{hole_index + 1} Ø#{hole[:diameter_mm]} (#{hole[:u_mm]}, #{hole[:v_mm]})"
          hole_grp.set_attribute(DICT_NAME, 'markup', true)
          hole_grp.set_attribute(DICT_NAME, 'drilling_id', drilling.id)
          hole_grp.set_attribute(DICT_NAME, 'hole_index', hole_index)
          hole_grp.set_attribute(DICT_NAME, 'hole_id', "#{drilling.id}:hole:#{hole_index}")
          h_entities = hole_grp.entities

          center = face_point_3d(face, hole[:u_mm], hole[:v_mm], offset_mm)
          h_entities.add_cpoint(center)

          cross = [2.5, hole[:diameter_mm] * 0.35].min.mm
          du = u_vec.clone
          du.length = cross
          dv = v_vec.clone
          dv.length = cross
          h_entities.add_line(center.offset(du), center.offset(du.reverse))
          h_entities.add_line(center.offset(dv), center.offset(dv.reverse))
          h_entities.add_circle(center, normal, (hole[:diameter_mm] / 2.0).mm, 24)
        end

        markup.erase! if m_entities.length == 0
      end
    end

    def build_plain_box(entities, w, h, t, core_color)
      corners = [
        [0, 0, 0], [w, 0, 0], [w, h, 0], [0, h, 0], # bottom: 0..3
        [0, 0, t], [w, 0, t], [w, h, t], [0, h, t]  # top: 4..7
      ].map { |x, y, z| Geom::Point3d.new(x, y, z) }
      quads = [
        [0, 3, 2, 1], # Face 6: Низ  (-Z)
        [4, 5, 6, 7], # Face 5: Верх (+Z)
        [0, 1, 5, 4], # Face 1: Ш1   (-Y)
        [2, 3, 7, 6], # Face 2: Ш2   (+Y)
        [0, 4, 7, 3], # Face 3: В1   (-X)
        [1, 2, 6, 5]  # Face 4: В2   (+X)
      ]
      faces = quads.map do |indexes|
        face = entities.add_face(indexes.map { |index| corners[index] })
        raise 'Could not create a panel face.' unless face

        face
      end

      orient_outward(faces, Geom::Point3d.new(w / 2.0, h / 2.0, t / 2.0))
      faces.each { |face| face.material = core_color }
    end

    def build_banded_box(entities, w, h, t, e1, e2, e3, e4, core_color)
      xs = [0.0]
      xs << e3 if e3 > 0
      xs << (w - e4) if e4 > 0
      xs << w

      ys = [0.0]
      ys << e1 if e1 > 0
      ys << (h - e2) if e2 > 0
      ys << h

      face_materials = []

      # Flat faces 6 (Низ, -Z) and 5 (Верх, +Z) subdivided by edge-band strips.
      (0...(xs.length - 1)).each do |ix|
        x0 = xs[ix]
        x1 = xs[ix + 1]
        is_w3 = e3 > 0 && ix == 0
        is_w4 = e4 > 0 && ix == xs.length - 2

        (0...(ys.length - 1)).each do |iy|
          y0 = ys[iy]
          y1 = ys[iy + 1]
          is_w1 = e1 > 0 && iy == 0
          is_w2 = e2 > 0 && iy == ys.length - 2

          mat = strip_material(is_w1, is_w2, is_w3, is_w4, core_color)
          face_materials << [add_quad(entities, [[x0, y0, 0], [x0, y1, 0], [x1, y1, 0], [x1, y0, 0]]), mat]
          face_materials << [add_quad(entities, [[x0, y0, t], [x1, y0, t], [x1, y1, t], [x0, y1, t]]), mat]
        end
      end

      # Edge faces 1 (Ш1, -Y) and 2 (Ш2, +Y), sharing vertices with the X subdivisions.
      (0...(xs.length - 1)).each do |ix|
        x0 = xs[ix]
        x1 = xs[ix + 1]
        is_h1 = e3 > 0 && ix == 0
        is_h2 = e4 > 0 && ix == xs.length - 2

        w1_mat = if e1 > 0
                   edge_color(edge_mm(PanelFace::W1))
                 elsif is_h1
                   edge_color(edge_mm(PanelFace::H1))
                 elsif is_h2
                   edge_color(edge_mm(PanelFace::H2))
                 else
                   core_color
                 end
        w2_mat = if e2 > 0
                   edge_color(edge_mm(PanelFace::W2))
                 elsif is_h1
                   edge_color(edge_mm(PanelFace::H1))
                 elsif is_h2
                   edge_color(edge_mm(PanelFace::H2))
                 else
                   core_color
                 end

        face_materials << [add_quad(entities, [[x0, 0, 0], [x1, 0, 0], [x1, 0, t], [x0, 0, t]]), w1_mat]
        face_materials << [add_quad(entities, [[x1, h, 0], [x0, h, 0], [x0, h, t], [x1, h, t]]), w2_mat]
      end

      # Edge faces 3 (В1, -X) and 4 (В2, +X), sharing vertices with the Y subdivisions.
      (0...(ys.length - 1)).each do |iy|
        y0 = ys[iy]
        y1 = ys[iy + 1]
        is_w1 = e1 > 0 && iy == 0
        is_w2 = e2 > 0 && iy == ys.length - 2

        h1_mat = if e3 > 0
                   edge_color(edge_mm(PanelFace::H1))
                 elsif is_w1
                   edge_color(edge_mm(PanelFace::W1))
                 elsif is_w2
                   edge_color(edge_mm(PanelFace::W2))
                 else
                   core_color
                 end
        h2_mat = if e4 > 0
                   edge_color(edge_mm(PanelFace::H2))
                 elsif is_w1
                   edge_color(edge_mm(PanelFace::W1))
                 elsif is_w2
                   edge_color(edge_mm(PanelFace::W2))
                 else
                   core_color
                 end

        face_materials << [add_quad(entities, [[0, y1, 0], [0, y0, 0], [0, y0, t], [0, y1, t]]), h1_mat]
        face_materials << [add_quad(entities, [[w, y0, 0], [w, y1, 0], [w, y1, t], [w, y0, t]]), h2_mat]
      end

      orient_outward(face_materials.map(&:first), Geom::Point3d.new(w / 2.0, h / 2.0, t / 2.0))
      face_materials.each { |face, mat| face.material = mat }
    end

    def add_quad(entities, coords)
      face = entities.add_face(coords.map { |x, y, z| Geom::Point3d.new(x, y, z) })
      raise 'Could not create a panel face.' unless face

      face
    end

    def strip_material(is_w1, is_w2, is_h1, is_h2, core_color)
      thicknesses = []
      thicknesses << edge_mm(PanelFace::W1) if is_w1
      thicknesses << edge_mm(PanelFace::W2) if is_w2
      thicknesses << edge_mm(PanelFace::H1) if is_h1
      thicknesses << edge_mm(PanelFace::H2) if is_h2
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

    def build_faces(raw_faces)
      edges_by_number = extract_face_edges(raw_faces)
      PanelFace::ALL_NUMBERS.each_with_object({}) do |number, result|
        result[number] = PanelFace.new(panel: self, number: number, edge_mm: edges_by_number[number])
      end
    end

    def apply_faces_update!(raw_faces)
      extract_face_edges(raw_faces).each do |number, edge_value|
        face(number).edge_mm = edge_value
      end
    end

    def extract_face_edges(raw_faces)
      return {} if raw_faces.nil?

      edges = {}
      case raw_faces
      when Array
        raw_faces.each do |entry|
          raise ArgumentError, 'Each face entry must be a Hash.' unless entry.is_a?(Hash)

          number = (entry['number'] || entry[:number]).to_i
          PanelFace.definition(number)
          has_edge = entry.key?('edge_mm') || entry.key?(:edge_mm)
          next unless has_edge

          edges[number] = entry.key?('edge_mm') ? entry['edge_mm'] : entry[:edge_mm]
        end
      when Hash
        raw_faces.each do |key, value|
          number = key.to_i
          PanelFace.definition(number)
          edges[number] = value.is_a?(Hash) ? (value.key?('edge_mm') ? value['edge_mm'] : value[:edge_mm]) : value
        end
      else
        raise ArgumentError, 'faces must be an Array of face objects or a Hash keyed by face number (1..6).'
      end
      edges
    end

    def snapshot_edges
      @faces.transform_values(&:edge_mm)
    end

    def restore_edges(previous_edges)
      previous_edges.each { |number, value| @faces[number].edge_mm = value }
    end

    def validate_edges!
      h1_h2 = (edge_mm(PanelFace::H1) || 0.0) + (edge_mm(PanelFace::H2) || 0.0)
      w1_w2 = (edge_mm(PanelFace::W1) || 0.0) + (edge_mm(PanelFace::W2) || 0.0)
      if h1_h2 >= @width_mm
        raise ArgumentError, 'Combined edge banding on faces 3 (В1) and 4 (В2) must be smaller than width_mm.'
      end
      if w1_w2 >= @height_mm
        raise ArgumentError, 'Combined edge banding on faces 1 (Ш1) and 2 (Ш2) must be smaller than height_mm.'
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
