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
    POSITION_PROPERTIES = %i[x_mm y_mm z_mm].freeze
    SIZE_PROPERTIES = %i[width_mm height_mm thickness_mm].freeze
    FACES_PROPERTY = :faces
    NAME_PROPERTY = :name
    MAX_NAME_LENGTH = 200
    ROTATION_AXES = {
      'x' => Geom::Vector3d.new(1, 0, 0),
      'y' => Geom::Vector3d.new(0, 1, 0),
      'z' => Geom::Vector3d.new(0, 0, 1)
    }.freeze

    attr_accessor :name, :width_mm, :height_mm, :thickness_mm
    attr_reader :faces

    # Generates the next unused default panel name ("Панель 1", "Панель 2", ...)
    # within the given PanelContainer (or at the model root when container is nil).
    def self.next_default_name(container = nil)
      registry = SketchupLink.object_registry
      siblings = if container
                   container.panel_ids.map { |panel_id| registry.find(panel_id) }.grep(Panel)
                 else
                   registry.ids.map { |object_id| registry.find(object_id) }
                           .select { |obj| obj.is_a?(Panel) && obj.container_id.nil? }
                 end
      used_names = siblings.map { |panel| panel.name.to_s.strip }
      index = 1
      loop do
        candidate = "Панель #{index}"
        return candidate unless used_names.include?(candidate)

        index += 1
      end
    end

    # Restores a Ruby object from an existing group without recreating geometry.
    def self.from_entity(group, id:, container_id:)
      width_mm = group.get_attribute(DICT_NAME, 'width_mm')
      height_mm = group.get_attribute(DICT_NAME, 'height_mm')
      thickness_mm = group.get_attribute(DICT_NAME, 'thickness_mm')
      return nil unless width_mm && height_mm && thickness_mm

      raw_name = group.get_attribute(DICT_NAME, 'name')
      name = raw_name.is_a?(String) && !raw_name.strip.empty? ? raw_name.strip : nil
      if name.nil? && group.name.is_a?(String) && !group.name.strip.empty? && group.name != 'Panel'
        name = group.name.strip
      end

      raw_faces = group.get_attribute(DICT_NAME, 'faces')
      parsed_faces = raw_faces.is_a?(String) ? JSON.parse(raw_faces, symbolize_names: true) : nil

      panel = new(
        id: id,
        name: name,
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
                   name: nil, faces: nil, container_id: nil, create_geometry: true)
      super(id: id, container_id: container_id)
      # Used only until the group exists; afterwards the transformation is the position.
      @name = normalize_initial_name(name)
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

    # Active base datum faces of the panel (exactly one per opposing pair):
    #   Width  (X): 3·В1 (default) or 4·В2
    #   Height (Y): 1·Ш1 (default) or 2·Ш2
    #   Thick  (Z): 6·Низ (default) or 5·Верх
    def base_face_for_width
      @faces[PanelFace::H2]&.is_base && !@faces[PanelFace::H1]&.is_base ? PanelFace::H2 : PanelFace::H1
    end

    def base_face_for_height
      @faces[PanelFace::W2]&.is_base && !@faces[PanelFace::W1]&.is_base ? PanelFace::W2 : PanelFace::W1
    end

    def base_face_for_thickness
      @faces[PanelFace::TOP]&.is_base && !@faces[PanelFace::BOTTOM]&.is_base ? PanelFace::TOP : PanelFace::BOTTOM
    end

    # Drillings referencing this panel (stored separately in ObjectRegistry).
    def drillings
      SketchupLink.object_registry.drillings_for_panel(@id)
    end

    # Cutouts referencing this panel (stored separately in ObjectRegistry).
    def cutouts
      SketchupLink.object_registry.cutouts_for_panel(@id)
    end

    # Finds the SketchUp child markup group representing a specific Drilling on this panel.
    def drilling_group(drilling_id, model = Sketchup.active_model)
      group = entity(model)
      return nil unless group

      group.entities.grep(Sketchup::Group).find do |child|
        next false unless child.valid?
        next false if child.get_attribute(DICT_NAME, 'axes_helper') == true

        child.get_attribute(DICT_NAME, 'id') == drilling_id ||
          child.get_attribute(DICT_NAME, 'drilling_id') == drilling_id
      end
    end

    # Finds the SketchUp child markup group representing a single hole inside a Drilling.
    def hole_group(drilling_id, hole_index, model = Sketchup.active_model)
      d_group = drilling_group(drilling_id, model)
      return nil unless d_group

      target_index = hole_index.to_i
      target_id = "#{drilling_id}:hole:#{target_index}"
      d_group.entities.grep(Sketchup::Group).find do |child|
        next false unless child.valid?

        child.get_attribute(DICT_NAME, 'id') == target_id ||
          child.get_attribute(DICT_NAME, 'hole_index') == target_index
      end
    end

    # Finds the SketchUp child markup group representing a specific Cutout on this panel.
    def cutout_group(cutout_id, model = Sketchup.active_model)
      group = entity(model)
      return nil unless group

      group.entities.grep(Sketchup::Group).find do |child|
        next false unless child.valid?
        next false if child.get_attribute(DICT_NAME, 'axes_helper') == true

        child.get_attribute(DICT_NAME, 'id') == cutout_id ||
          child.get_attribute(DICT_NAME, 'cutout_id') == cutout_id
      end
    end

    # Finds the SketchUp child markup group representing a single shape inside a Cutout.
    def cutout_shape_group(cutout_id, shape_index, model = Sketchup.active_model)
      c_group = cutout_group(cutout_id, model)
      return nil unless c_group

      target_index = shape_index.to_i
      target_id = "#{cutout_id}:shape:#{target_index}"
      c_group.entities.grep(Sketchup::Group).find do |child|
        next false unless child.valid?

        child.get_attribute(DICT_NAME, 'id') == target_id ||
          child.get_attribute(DICT_NAME, 'shape_index') == target_index
      end
    end

    # Returns all Sketchup::Face entities inside the panel group tagged with the
    # canonical face ID ("<panel_id>:face:<1..6>").
    def face_entities(face_number, model = Sketchup.active_model)
      group = entity(model)
      return [] unless group && group.valid?

      target_id = "#{@id}:face:#{face_number.to_i}"
      group.entities.grep(Sketchup::Face).select do |su_face|
        su_face.valid? && su_face.get_attribute(DICT_NAME, 'id') == target_id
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

    # Returns [u_base_face_number, v_base_face_number] where U = 0 and V = 0 on face_number (1..6).
    def face_axis_base_faces(face_number)
      face(face_number).axis_base_faces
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
      group.set_attribute(DICT_NAME, 'name', @name)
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
      properties = HashUtils.symbolize_keys(properties)
      allowed = POSITION_PROPERTIES + SIZE_PROPERTIES + [FACES_PROPERTY, NAME_PROPERTY]
      unknown = properties.keys - allowed
      raise ArgumentError, "Unsupported properties: #{unknown.join(', ')}." unless unknown.empty?

      position = properties.select { |name, _value| POSITION_PROPERTIES.include?(name) }
      size = properties.select { |name, _value| SIZE_PROPERTIES.include?(name) }
      has_faces = properties.key?(FACES_PROPERTY)
      has_name = properties.key?(NAME_PROPERTY)
      new_name = validate_name!(properties[NAME_PROPERTY]) if has_name

      previous_name = @name
      previous_size = [@width_mm, @height_mm, @thickness_mm]
      previous_faces = snapshot_faces
      geometry_changes = !size.empty? || has_faces || !position.empty?

      model = Sketchup.active_model
      work = lambda do
        model.start_operation("Update #{@id}", true)
        begin
          @name = new_name if has_name
          size.each { |name, value| public_send("#{name}=", value) }
          apply_faces_update!(properties[FACES_PROPERTY]) if has_faces
          validate_edges!
          group = entity(model)
          if group
            group.name = @name if has_name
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
          @name = previous_name
          @width_mm, @height_mm, @thickness_mm = previous_size
          restore_faces(previous_faces)
          raise
        end
      end

      if geometry_changes
        EditContext.with_panel_closed(model, self, &work)
      else
        work.call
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
        name: @name,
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
      group.name = @name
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

      panel_cutouts = cutouts
      applied_cutouts = panel_cutouts.select(&:applied)
      inner_color = bore_color(core_color)

      if applied_cutouts.empty?
        build_box_geometry(entities, w, h, t, e1, e2, e3, e4, core_color)
      else
        body = entities.add_group
        build_box_geometry(body.entities, w, h, t, e1, e2, e3, e4, core_color)
        body = apply_cutout_solids(entities, body, applied_cutouts, inner_color)
        body.explode if body && body.valid?
      end

      panel_drillings = drillings
      unless panel_drillings.empty?
        applied_drillings = panel_drillings.select(&:applied)
        apply_drilling_holes(entities, applied_drillings, inner_color) unless applied_drillings.empty?
      end

      tag_panel_faces(entities)

      build_drilling_markup(entities, panel_drillings) unless panel_drillings.empty?
      build_cutout_markup(entities, panel_cutouts) unless panel_cutouts.empty?
    end

    def build_box_geometry(entities, w, h, t, e1, e2, e3, e4, core_color)
      if e1 == 0 && e2 == 0 && e3 == 0 && e4 == 0
        build_plain_box(entities, w, h, t, core_color)
      else
        build_banded_box(entities, w, h, t, e1, e2, e3, e4, core_color)
      end
    end

    # Applies all through-cutouts onto the manifold panel body group via Solid Tools subtraction.
    # Each cutter solid is oversized past the entry/exit faces and outer boundary edges so there
    # are zero coplanar faces and edge-banding strips remain cleanly preserved on uncut surfaces.
    def apply_cutout_solids(entities, body, applied_cutouts, inner_color)
      applied_cutouts.each do |cutout|
        cutout.shapes.each do |shape|
          body = cut_single_shape_solid(entities, body, cutout.face_number, shape, inner_color)
        end
      end
      body
    end

    def cut_single_shape_solid(entities, body, face_number, shape, inner_color)
      return body unless body && body.valid?

      u_max, v_max, max_depth = face_dimensions_mm(face_number)
      normal = face_outward_normal(face_number)
      pad_mm = 2.0

      pts_2d = cutout_cutter_polygon_2d(shape, u_max, v_max, pad_mm)
      return body if pts_2d.nil? || pts_2d.length < 3

      pts_3d = pts_2d.map { |u, v| face_point_3d(face_number, u, v, pad_mm) }
      cutter = entities.add_group
      c_entities = cutter.entities
      face = c_entities.add_face(pts_3d)
      unless face && face.valid?
        cutter.erase! if cutter.valid?
        return body
      end

      face.reverse! if face.normal.dot(normal) < 0
      face.pushpull(-(max_depth + 2.0 * pad_mm).mm)
      c_entities.grep(Sketchup::Face).each do |f|
        f.material = inner_color
        f.back_material = inner_color
      end

      unless body.manifold? && cutter.manifold? && cutter.respond_to?(:subtract)
        puts "SketchUp Link skipped cutout on panel #{@id}: non-manifold solid (body=#{body.manifold?}, cutter=#{cutter.manifold?})."
        cutter.erase! if cutter.valid?
        return body
      end

      # SketchUp Ruby API: receiver.subtract(target) computes target - receiver (this is subtracted from arg).
      result = cutter.subtract(body)
      if result && result.valid?
        result
      else
        cutter.erase! if cutter.valid?
        body
      end
    rescue StandardError => error
      puts "SketchUp Link could not apply cutout shape on panel #{@id} face #{face_number}: #{error.message}"
      cutter.erase! if defined?(cutter) && cutter && cutter.valid?
      body
    end

    def cutout_cutter_polygon_2d(shape, u_max, v_max, pad_mm)
      case shape[:kind]
      when 'fillet'
        cutout_fillet_cutter_2d(shape[:corner], shape[:radius_mm].to_f, shape[:segments] || 16, u_max, v_max, pad_mm)
      when 'rect'
        u0 = shape[:u_mm].to_f
        v0 = shape[:v_mm].to_f
        u1 = u0 + shape[:width_u_mm].to_f
        v1 = v0 + shape[:height_v_mm].to_f
        ext_u0 = u0 <= 0.05
        ext_u1 = u1 >= u_max - 0.05
        ext_v0 = v0 <= 0.05
        ext_v1 = v1 >= v_max - 0.05
        cu0 = ext_u0 ? -pad_mm : u0
        cu1 = ext_u1 ? u_max + pad_mm : u1
        cv0 = ext_v0 ? -pad_mm : v0
        cv1 = ext_v1 ? v_max + pad_mm : v1
        cr = shape[:corner_radius_mm].to_f
        rounded_rect_polygon_2d(
          cu0, cv0, cu1, cv1,
          r_bl: (!ext_u0 && !ext_v0) ? cr : 0.0,
          r_br: (!ext_u1 && !ext_v0) ? cr : 0.0,
          r_tr: (!ext_u1 && !ext_v1) ? cr : 0.0,
          r_tl: (!ext_u0 && !ext_v1) ? cr : 0.0
        )
      when 'circle'
        cu = shape[:u_mm].to_f
        cv = shape[:v_mm].to_f
        r = shape[:radius_mm].to_f
        segs = [[shape[:segments].to_i, 8].max, 64].min
        (0...segs).map do |i|
          a = 2.0 * Math::PI * i / segs
          [cu + r * Math.cos(a), cv + r * Math.sin(a)]
        end
      end
    end

    def cutout_fillet_cutter_2d(corner, r, segs, u_max, v_max, pad)
      return nil if r <= 0.1 || r >= [u_max, v_max].min

      n = [[segs.to_i, 4].max, 64].min
      pts = []
      case corner
      when 'u0_v0'
        pts << [r, -pad] << [r, 0.0]
        (1...n).each do |i|
          a = 1.5 * Math::PI - 0.5 * Math::PI * i / n
          pts << [r + r * Math.cos(a), r + r * Math.sin(a)]
        end
        pts << [0.0, r] << [-pad, r] << [-pad, -pad]
      when 'u1_v0'
        pts << [u_max + pad, r] << [u_max, r]
        (1...n).each do |i|
          a = -0.5 * Math::PI * i / n
          pts << [u_max - r + r * Math.cos(a), r + r * Math.sin(a)]
        end
        pts << [u_max - r, 0.0] << [u_max - r, -pad] << [u_max + pad, -pad]
      when 'u1_v1'
        pts << [u_max - r, v_max + pad] << [u_max - r, v_max]
        (1...n).each do |i|
          a = 0.5 * Math::PI - 0.5 * Math::PI * i / n
          pts << [u_max - r + r * Math.cos(a), v_max - r + r * Math.sin(a)]
        end
        pts << [u_max, v_max - r] << [u_max + pad, v_max - r] << [u_max + pad, v_max + pad]
      when 'u0_v1'
        pts << [-pad, v_max - r] << [0.0, v_max - r]
        (1...n).each do |i|
          a = Math::PI - 0.5 * Math::PI * i / n
          pts << [r + r * Math.cos(a), v_max - r + r * Math.sin(a)]
        end
        pts << [r, v_max] << [r, v_max + pad] << [-pad, v_max + pad]
      else
        return nil
      end
      dedupe_polygon_2d(pts)
    end

    def cutout_fillet_arc_2d(corner, r, segs, u_max, v_max)
      n = [[segs.to_i, 4].max, 64].min
      case corner
      when 'u0_v0'
        cx = r
        cy = r
        corner_pt = [0.0, 0.0]
        arc = (0..n).map { |i| a = 1.5 * Math::PI - 0.5 * Math::PI * i / n; [cx + r * Math.cos(a), cy + r * Math.sin(a)] }
      when 'u1_v0'
        cx = u_max - r
        cy = r
        corner_pt = [u_max, 0.0]
        arc = (0..n).map { |i| a = -0.5 * Math::PI * i / n; [cx + r * Math.cos(a), cy + r * Math.sin(a)] }
      when 'u1_v1'
        cx = u_max - r
        cy = v_max - r
        corner_pt = [u_max, v_max]
        arc = (0..n).map { |i| a = 0.5 * Math::PI - 0.5 * Math::PI * i / n; [cx + r * Math.cos(a), cy + r * Math.sin(a)] }
      when 'u0_v1'
        cx = r
        cy = v_max - r
        corner_pt = [0.0, v_max]
        arc = (0..n).map { |i| a = Math::PI - 0.5 * Math::PI * i / n; [cx + r * Math.cos(a), cy + r * Math.sin(a)] }
      else
        return nil
      end
      { center: [cx, cy], corner: corner_pt, arc: arc }
    end

    def rounded_rect_polygon_2d(u0, v0, u1, v1, r_bl: 0.0, r_br: 0.0, r_tr: 0.0, r_tl: 0.0, segs: 8)
      max_r = [((u1 - u0) / 2.0) - 0.05, ((v1 - v0) / 2.0) - 0.05, 0.0].max
      r_bl = [r_bl.to_f, max_r].min
      r_br = [r_br.to_f, max_r].min
      r_tr = [r_tr.to_f, max_r].min
      r_tl = [r_tl.to_f, max_r].min
      pts = []

      # Bottom-left (u0, v0)
      if r_bl > 0.1
        (0..segs).each { |i| a = Math::PI + 0.5 * Math::PI * i / segs; pts << [u0 + r_bl + r_bl * Math.cos(a), v0 + r_bl + r_bl * Math.sin(a)] }
      else
        pts << [u0, v0]
      end
      # Bottom-right (u1, v0)
      if r_br > 0.1
        (0..segs).each { |i| a = 1.5 * Math::PI + 0.5 * Math::PI * i / segs; pts << [u1 - r_br + r_br * Math.cos(a), v0 + r_br + r_br * Math.sin(a)] }
      else
        pts << [u1, v0]
      end
      # Top-right (u1, v1)
      if r_tr > 0.1
        (0..segs).each { |i| a = 0.5 * Math::PI * i / segs; pts << [u1 - r_tr + r_tr * Math.cos(a), v1 - r_tr + r_tr * Math.sin(a)] }
      else
        pts << [u1, v1]
      end
      # Top-left (u0, v1)
      if r_tl > 0.1
        (0..segs).each { |i| a = 0.5 * Math::PI + 0.5 * Math::PI * i / segs; pts << [u0 + r_tl + r_tl * Math.cos(a), v1 - r_tl + r_tl * Math.sin(a)] }
      else
        pts << [u0, v1]
      end

      dedupe_polygon_2d(pts)
    end

    def dedupe_polygon_2d(pts)
      result = []
      pts.each do |pt|
        if result.empty? || (pt[0] - result.last[0]).abs > 0.01 || (pt[1] - result.last[1]).abs > 0.01
          result << pt
        end
      end
      if result.length > 1 && (result.first[0] - result.last[0]).abs <= 0.01 && (result.first[1] - result.last[1]).abs <= 0.01
        result.pop
      end
      result
    end

    # Draws non-destructive cutout contours, base-edge highlight, construction points and base axes
    # slightly proud of the target face so cutouts can be previewed and selected in SketchUp.
    def build_cutout_markup(entities, panel_cutouts)
      offset_mm = 0.25

      panel_cutouts.each do |cutout|
        markup = entities.add_group
        markup.name = cutout.name
        markup.set_attribute(DICT_NAME, 'id', cutout.id)
        markup.set_attribute(DICT_NAME, 'markup', true)
        markup.set_attribute(DICT_NAME, 'cutout_id', cutout.id)
        m_entities = markup.entities

        face_num = cutout.face_number
        u_max, v_max, _max_depth = face_dimensions_mm(face_num)
        normal = face_outward_normal(face_num)
        u_vec, v_vec = face_axes_3d(face_num)

        # Highlight the base reference edge of the cutout drawing on the target face.
        draw_cutout_reference_edge(m_entities, face_num, cutout.reference_edge, u_max, v_max, offset_mm)

        cutout.shapes.each_with_index do |shape, shape_index|
          shape_grp = m_entities.add_group
          shape_grp.name = cutout_shape_label(shape, shape_index)
          shape_id = "#{cutout.id}:shape:#{shape_index}"
          shape_grp.set_attribute(DICT_NAME, 'id', shape_id)
          shape_grp.set_attribute(DICT_NAME, 'markup', true)
          shape_grp.set_attribute(DICT_NAME, 'cutout_id', cutout.id)
          shape_grp.set_attribute(DICT_NAME, 'shape_index', shape_index)
          shape_grp.set_attribute(DICT_NAME, 'shape_id', shape_id)
          s_entities = shape_grp.entities

          case shape[:kind]
          when 'fillet'
            info = cutout_fillet_arc_2d(shape[:corner], shape[:radius_mm].to_f, shape[:segments] || 16, u_max, v_max)
            next unless info

            arc_3d = info[:arc].map { |u, v| face_point_3d(face_num, u, v, offset_mm) }
            s_entities.add_curve(arc_3d)
            center_3d = face_point_3d(face_num, info[:center][0], info[:center][1], offset_mm)
            s_entities.add_cpoint(center_3d)
            unless cutout.applied
              corner_3d = face_point_3d(face_num, info[:corner][0], info[:corner][1], offset_mm)
              s_entities.add_line(arc_3d.first, corner_3d)
              s_entities.add_line(corner_3d, arc_3d.last)
            end
          when 'rect'
            u0 = shape[:u_mm].to_f
            v0 = shape[:v_mm].to_f
            wu = shape[:width_u_mm].to_f
            hv = shape[:height_v_mm].to_f
            u1 = u0 + wu
            v1 = v0 + hv
            cr = shape[:corner_radius_mm].to_f
            ext_u0 = u0 <= 0.05
            ext_u1 = u1 >= u_max - 0.05
            ext_v0 = v0 <= 0.05
            ext_v1 = v1 >= v_max - 0.05
            loop_2d = rounded_rect_polygon_2d(
              u0, v0, u1, v1,
              r_bl: (!ext_u0 && !ext_v0) ? cr : 0.0,
              r_br: (!ext_u1 && !ext_v0) ? cr : 0.0,
              r_tr: (!ext_u1 && !ext_v1) ? cr : 0.0,
              r_tl: (!ext_u0 && !ext_v1) ? cr : 0.0
            )
            loop_3d = loop_2d.map { |u, v| face_point_3d(face_num, u, v, offset_mm) }
            loop_3d.each_with_index do |pt, idx|
              nxt = loop_3d[(idx + 1) % loop_3d.length]
              s_entities.add_line(pt, nxt) if pt.distance(nxt) > 0.02.mm
            end
            center_3d = face_point_3d(face_num, u0 + wu / 2.0, v0 + hv / 2.0, offset_mm)
            s_entities.add_cpoint(center_3d)
            unless cutout.applied
              s_entities.add_line(
                face_point_3d(face_num, u0, v0, offset_mm),
                face_point_3d(face_num, u1, v1, offset_mm)
              )
              s_entities.add_line(
                face_point_3d(face_num, u1, v0, offset_mm),
                face_point_3d(face_num, u0, v1, offset_mm)
              )
            end
          when 'circle'
            cu = shape[:u_mm].to_f
            cv = shape[:v_mm].to_f
            r = shape[:radius_mm].to_f
            segs = [[shape[:segments].to_i, 8].max, 64].min
            center_3d = face_point_3d(face_num, cu, cv, offset_mm)
            s_entities.add_cpoint(center_3d)
            s_entities.add_circle(center_3d, normal, r.mm, segs)
            cross = [3.5, r * 0.35].min.mm
            du = u_vec.clone
            du.length = cross
            dv = v_vec.clone
            dv.length = cross
            s_entities.add_line(center_3d.offset(du), center_3d.offset(du.reverse))
            s_entities.add_line(center_3d.offset(dv), center_3d.offset(dv.reverse))
          end

          shape_grp.erase! if s_entities.length == 0
        end

        build_face_axes_markup(m_entities, face_num, 'cutout_id', cutout.id, offset_mm + 0.05)

        markup.erase! if m_entities.length == 0
      end
    end

    def draw_cutout_reference_edge(m_entities, face_num, ref_edge, u_max, v_max, offset_mm)
      u_base_num, v_base_num = face_axis_base_faces(face_num)
      p1, p2 = if ref_edge == v_base_num
                 [face_point_3d(face_num, 0.0, 0.0, offset_mm), face_point_3d(face_num, u_max, 0.0, offset_mm)]
               elsif ref_edge == PanelFace.opposite_face(v_base_num)
                 [face_point_3d(face_num, 0.0, v_max, offset_mm), face_point_3d(face_num, u_max, v_max, offset_mm)]
               elsif ref_edge == u_base_num
                 [face_point_3d(face_num, 0.0, 0.0, offset_mm), face_point_3d(face_num, 0.0, v_max, offset_mm)]
               elsif ref_edge == PanelFace.opposite_face(u_base_num)
                 [face_point_3d(face_num, u_max, 0.0, offset_mm), face_point_3d(face_num, u_max, v_max, offset_mm)]
               end
      return unless p1 && p2 && p1.distance(p2) > 0.05.mm

      edge = m_entities.add_line(p1, p2)
      edge.material = Sketchup::Color.new(245, 158, 11) if edge
    end

    def cutout_shape_label(shape, idx)
      n = idx + 1
      case shape[:kind]
      when 'fillet'
        "Скругление ##{n} R#{format_axis_mm(shape[:radius_mm])} (#{shape[:corner]})"
      when 'rect'
        "Выпил ##{n} #{format_axis_mm(shape[:width_u_mm])}×#{format_axis_mm(shape[:height_v_mm])} (#{format_axis_mm(shape[:u_mm])}, #{format_axis_mm(shape[:v_mm])})"
      when 'circle'
        "Круглый вырез ##{n} Ø#{format_axis_mm(shape[:radius_mm].to_f * 2)} (#{format_axis_mm(shape[:u_mm])}, #{format_axis_mm(shape[:v_mm])})"
      else
        "Вырез ##{n}"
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
      flip_w = base_face_for_width == PanelFace::H2
      flip_h = base_face_for_height == PanelFace::W2
      flat_holes.each do |face_number, hole|
        cut_depth = cut_single_hole(entities, face_number, hole, inner_color, nil)
        next unless cut_depth && cut_depth > 0

        r = hole[:diameter_mm] / 2.0
        z_min = face_number == 5 ? (@thickness_mm - cut_depth) : 0.0
        z_max = face_number == 5 ? @thickness_mm.to_f : cut_depth
        phys_x = flip_w ? (@width_mm - hole[:u_mm]) : hole[:u_mm]
        phys_y = flip_h ? (@height_mm - hole[:v_mm]) : hole[:v_mm]
        flat_cylinders << {
          x_mm: phys_x,
          y_mm: phys_y,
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
      flip_w = base_face_for_width == PanelFace::H2
      flip_h = base_face_for_height == PanelFace::W2
      flip_t = base_face_for_thickness == PanelFace::TOP
      u_raw = hole[:u_mm]
      v_phys = flip_t ? (@thickness_mm - hole[:v_mm]) : hole[:v_mm]
      limit = nil

      flat_cylinders.each do |cyl|
        next if (v_phys + r_edge) < cyl[:z_min_mm] - 0.1 || (v_phys - r_edge) > cyl[:z_max_mm] + 0.1

        wall_dist = case face_number
                    when 1
                      u_phys = flip_w ? (@width_mm - u_raw) : u_raw
                      next unless (u_phys - cyl[:x_mm]).abs < (cyl[:r_mm] + r_edge)
                      cyl[:y_mm] - cyl[:r_mm]
                    when 2
                      u_phys = flip_w ? (@width_mm - u_raw) : u_raw
                      next unless (u_phys - cyl[:x_mm]).abs < (cyl[:r_mm] + r_edge)
                      (@height_mm - cyl[:y_mm]) - cyl[:r_mm]
                    when 3
                      u_phys = flip_h ? (@height_mm - u_raw) : u_raw
                      next unless (u_phys - cyl[:y_mm]).abs < (cyl[:r_mm] + r_edge)
                      cyl[:x_mm] - cyl[:r_mm]
                    when 4
                      u_phys = flip_h ? (@height_mm - u_raw) : u_raw
                      next unless (u_phys - cyl[:y_mm]).abs < (cyl[:r_mm] + r_edge)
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
        markup.set_attribute(DICT_NAME, 'id', drilling.id)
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
          hole_id = "#{drilling.id}:hole:#{hole_index}"
          hole_grp.set_attribute(DICT_NAME, 'id', hole_id)
          hole_grp.set_attribute(DICT_NAME, 'markup', true)
          hole_grp.set_attribute(DICT_NAME, 'drilling_id', drilling.id)
          hole_grp.set_attribute(DICT_NAME, 'hole_index', hole_index)
          hole_grp.set_attribute(DICT_NAME, 'hole_id', hole_id)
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

        build_face_axes_markup(m_entities, face, 'drilling_id', drilling.id, offset_mm + 0.05)

        markup.erase! if m_entities.length == 0
      end
    end

    # Adds a child subgroup inside a Drilling or Cutout markup group showing the panel's
    # active base-face coordinate system on the target face:
    # - origin (U=0, V=0) at the intersection of the panel's base faces,
    # - red +U arrow starting on the U=0 base face,
    # - green +V arrow starting on the V=0 base face.
    def build_face_axes_markup(m_entities, face_num, owner_attr_key, owner_id, offset_mm)
      u_max, v_max, _max_depth = face_dimensions_mm(face_num)
      return if u_max <= 1.0 || v_max <= 1.0

      normal = face_outward_normal(face_num)
      u_base_num, v_base_num = face_axis_base_faces(face_num)
      u_base_def = PanelFace.definition(u_base_num)
      v_base_def = PanelFace.definition(v_base_num)
      u_base_label = "#{u_base_def[:number]}·#{u_base_def[:code]}"
      v_base_label = "#{v_base_def[:number]}·#{v_base_def[:code]}"

      axes_grp = m_entities.add_group
      axes_grp.name = "Базовые оси U (от #{u_base_label}), V (от #{v_base_label})"
      axes_grp.set_attribute(DICT_NAME, 'markup', true)
      axes_grp.set_attribute(DICT_NAME, owner_attr_key, owner_id)
      axes_grp.set_attribute(DICT_NAME, 'axes_helper', true)
      a_entities = axes_grp.entities

      is_flat = PanelFace.definition(face_num)[:kind] == 'face'
      margin = is_flat ? [3.0, u_max * 0.08, v_max * 0.08].min : [2.0, u_max * 0.08, v_max * 0.22].min

      # Exact (U=0, V=0) origin corner at the panel's active base faces.
      origin_pt = face_point_3d(face_num, 0.0, 0.0, offset_mm)
      a_entities.add_cpoint(origin_pt)

      # Red +U arrow: tail rests directly on the U=0 base face, shifted inward by `margin` along V.
      u_len = is_flat ? [45.0, u_max * 0.28].min : [40.0, u_max * 0.25].min
      if u_len > 2.0
        u_start = face_point_3d(face_num, 0.0, margin, offset_mm)
        u_end = face_point_3d(face_num, u_len, margin, offset_mm)
        draw_face_arrow(
          a_entities,
          u_start,
          u_end,
          normal,
          Sketchup::Color.new(239, 68, 68),
          max_head_mm: is_flat ? 6.0 : 4.5,
          base_tick_mm: is_flat ? 3.0 : 2.0
        )
      end

      # Green +V arrow: tail rests directly on the V=0 base face, shifted inward by `margin` along U.
      v_len = is_flat ? [45.0, v_max * 0.28].min : [14.0, v_max * 0.72].min
      if v_len > 2.0
        v_start = face_point_3d(face_num, margin, 0.0, offset_mm)
        v_end = face_point_3d(face_num, margin, v_len, offset_mm)
        draw_face_arrow(
          a_entities,
          v_start,
          v_end,
          normal,
          Sketchup::Color.new(34, 197, 94),
          max_head_mm: is_flat ? 6.0 : 3.5,
          base_tick_mm: is_flat ? 3.0 : 2.0
        )
      end

      axes_grp.erase! if a_entities.length == 0
    end

    def draw_face_arrow(entities, start_pt, end_pt, normal, color, max_head_mm: 6.0, base_tick_mm: 3.0)
      dist = start_pt.distance(end_pt)
      return if dist <= 0.5.mm

      dir = end_pt - start_pt
      dir.length = 1.0
      perp = normal * dir
      return if perp.length < 1e-6

      perp.length = 1.0
      dist_mm = dist.to_mm
      head_len = [dist_mm * 0.36, max_head_mm].min.mm
      head_half_w = (head_len.to_mm * 0.38).mm

      shaft_end = end_pt.offset(dir.reverse, head_len)
      shaft = entities.add_line(start_pt, shaft_end)
      shaft.material = color if shaft

      if base_tick_mm > 0
        tick_vec = perp.clone
        tick_vec.length = base_tick_mm.mm
        tick = entities.add_line(start_pt.offset(tick_vec), start_pt.offset(tick_vec.reverse))
        tick.material = color if tick
      end

      left_wing = shaft_end.offset(perp, head_half_w)
      right_wing = shaft_end.offset(perp.reverse, head_half_w)
      head_face = entities.add_face([end_pt, left_wing, right_wing])
      if head_face
        head_face.reverse! if head_face.normal.dot(normal) < 0
        head_face.material = color
        head_face.back_material = color
      end
    end

    def format_axis_mm(value)
      rounded = value.to_f.round(1)
      rounded == rounded.to_i ? rounded.to_i.to_s : format('%.1f', rounded)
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
      edges_by_number, bases_by_number = extract_face_properties(raw_faces)
      faces = PanelFace::ALL_NUMBERS.each_with_object({}) do |number, result|
        result[number] = PanelFace.new(
          panel: self,
          number: number,
          edge_mm: edges_by_number[number],
          is_base: bases_by_number.key?(number) ? bases_by_number[number] : nil
        )
      end
      normalize_base_faces!(faces)
      faces
    end

    def apply_faces_update!(raw_faces)
      edges_by_number, bases_by_number = extract_face_properties(raw_faces)
      edges_by_number.each do |number, edge_value|
        face(number).edge_mm = edge_value
      end
      unless bases_by_number.empty?
        bases_by_number.each do |number, is_base|
          face(number).is_base = !!is_base
          face(PanelFace.opposite_face(number)).is_base = !is_base if is_base
        end
        normalize_base_faces!(@faces)
      end
    end

    def normalize_base_faces!(faces)
      [
        [PanelFace::W1, PanelFace::W2],
        [PanelFace::H1, PanelFace::H2],
        [PanelFace::BOTTOM, PanelFace::TOP]
      ].each do |default_num, alt_num|
        use_alt = faces[alt_num].is_base && !faces[default_num].is_base
        faces[default_num].is_base = !use_alt
        faces[alt_num].is_base = use_alt
      end
    end

    def extract_face_properties(raw_faces)
      return [{}, {}] if raw_faces.nil?

      edges = {}
      bases = {}
      case raw_faces
      when Array
        raw_faces.each do |entry|
          raise ArgumentError, 'Each face entry must be a Hash.' unless entry.is_a?(Hash)

          entry = HashUtils.symbolize_keys(entry)
          number = entry[:number].to_i
          PanelFace.definition(number)
          edges[number] = entry[:edge_mm] if entry.key?(:edge_mm)
          bases[number] = !!entry[:is_base] if entry.key?(:is_base)
        end
      when Hash
        raw_faces.each do |key, value|
          number = key.to_s.to_i
          PanelFace.definition(number)
          if value.is_a?(Hash)
            value = HashUtils.symbolize_keys(value)
            edges[number] = value[:edge_mm] if value.key?(:edge_mm)
            bases[number] = !!value[:is_base] if value.key?(:is_base)
          else
            edges[number] = value
          end
        end
      else
        raise ArgumentError, 'faces must be an Array of face objects or a Hash keyed by face number (1..6).'
      end
      [edges, bases]
    end

    def snapshot_faces
      @faces.transform_values { |f| [f.edge_mm, f.is_base] }
    end

    def restore_faces(previous_faces)
      previous_faces.each do |number, (edge_val, base_val)|
        @faces[number].edge_mm = edge_val
        @faces[number].is_base = base_val
      end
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

    # Tags every outer Sketchup::Face created during build_geometry (while the group is
    # closed and strictly in local coordinates) with its canonical WebUI selection ID
    # ("<panel_id>:face:<1..6>") and face_number, so selection never inspects geometry.
    def tag_panel_faces(entities)
      eps = 0.05.mm
      specs = PanelFace::ALL_NUMBERS.map { |num| [num, *face_plane_spec(num)] }
      entities.grep(Sketchup::Face).each do |su_face|
        next unless su_face.valid?

        matched_num = specs.find do |_num, expected_normal, axis, target_coord|
          next false unless su_face.normal.dot(expected_normal) > 0.99

          su_face.vertices.all? { |v| (v.position.public_send(axis) - target_coord).abs < eps }
        end&.first
        next unless matched_num

        su_face.set_attribute(DICT_NAME, 'id', "#{@id}:face:#{matched_num}")
        su_face.set_attribute(DICT_NAME, 'face_number', matched_num)
      end
    end

    def normalize_initial_name(value)
      if value.is_a?(String)
        trimmed = value.strip
        return trimmed[0, MAX_NAME_LENGTH] unless trimmed.empty?
      end
      'Панель'
    end

    def validate_name!(value)
      unless value.is_a?(String) && value.strip.length.between?(1, MAX_NAME_LENGTH)
        raise ArgumentError, "name must contain 1 through #{MAX_NAME_LENGTH} characters."
      end

      value.strip
    end

    def face_plane_spec(face_number)
      case face_number
      when PanelFace::W1 then [Geom::Vector3d.new(0, -1, 0), :y, 0.0]
      when PanelFace::W2 then [Geom::Vector3d.new(0, 1, 0), :y, @height_mm.mm]
      when PanelFace::H1 then [Geom::Vector3d.new(-1, 0, 0), :x, 0.0]
      when PanelFace::H2 then [Geom::Vector3d.new(1, 0, 0), :x, @width_mm.mm]
      when PanelFace::TOP then [Geom::Vector3d.new(0, 0, 1), :z, @thickness_mm.mm]
      when PanelFace::BOTTOM then [Geom::Vector3d.new(0, 0, -1), :z, 0.0]
      end
    end

  end
end
