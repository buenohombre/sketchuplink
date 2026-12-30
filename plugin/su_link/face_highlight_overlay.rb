module SketchupLink
  # Viewport overlay (SketchUp 2023+ Sketchup::Overlay) that highlights a panel edge face
  # selected via the cyclic edge button in Panel Containers (SelectObject with :face:<n>).
  #
  # Draws a translucent 3D face tint, an always-visible 2D face contour (so edges facing
  # away from the camera or tucked behind adjacent panels remain visible), and an external
  # 2D-projected arrow pointing at the face center along its outward normal.
  # No model geometry, materials, or undo history are modified.
  module FaceHighlightOverlay
    OVERLAY_ID = 'sketchup_link.face_highlight'.freeze
    OVERLAY_NAME = 'SketchUp Link Face Highlight'.freeze
    OVERLAY_DESCRIPTION = 'Highlights the panel face selected from Panel Containers.'.freeze

    FILL_COLOR = Sketchup::Color.new(255, 102, 0, 110)
    HALO_COLOR = Sketchup::Color.new(15, 23, 42, 195)
    ACCENT_COLOR = Sketchup::Color.new(255, 92, 0, 255)

    MIN_ARROW_MM = 35.0
    MAX_ARROW_MM = 280.0
    ARROW_TARGET_PIXELS = 68.0
    MIN_PROJECTED_ARROW_PX = 14.0
    ARROW_HEAD_MAX_PX = 18.0
    ARROW_HEAD_HALF_W_PX = 7.5
    FILL_OFFSET_MM = 0.3

    if defined?(Sketchup::Overlay)
      class Renderer < Sketchup::Overlay
        def initialize
          super(OVERLAY_ID, OVERLAY_NAME)
          self.description = OVERLAY_DESCRIPTION if respond_to?(:description=)
        end

        def draw(view)
          FaceHighlightOverlay.draw(view)
        rescue StandardError => error
          puts "SketchUp Link: face highlight overlay draw failed: #{error.class}: #{error.message}"
        end

        def getExtents
          FaceHighlightOverlay.extents
        rescue StandardError
          Geom::BoundingBox.new
        end
      end
    end

    @target = nil
    @updating_selection = false
    @overlays = {}.compare_by_identity

    class << self
      def supported?
        defined?(Sketchup::Overlay) ? true : false
      end

      # Registers the overlay on the given model (idempotent across reloads and model switches).
      def attach(model = Sketchup.active_model)
        return nil unless supported? && model && model.respond_to?(:overlays)

        @target = nil
        existing = model.overlays.find { |ov| ov.overlay_id == OVERLAY_ID }
        current = @overlays[model]
        if existing && existing.equal?(current)
          return existing
        end

        model.overlays.remove(existing) if existing
        renderer = Renderer.new
        model.overlays.add(renderer)
        @overlays[model] = renderer
        renderer
      rescue StandardError => error
        puts "SketchUp Link: could not attach face highlight overlay: #{error.class}: #{error.message}"
        nil
      end

      # Runs a block while suppressing selection-change auto-clearing (used by SelectObject
      # while programmatically replacing model.selection).
      def without_selection_clear
        previous = @updating_selection
        @updating_selection = true
        yield
      ensure
        @updating_selection = previous
      end

      # Activates the highlight for the specified panel face.
      def highlight(model, panel, face_number, expected_selection_id:)
        return unless supported? && model && panel

        overlay = ensure_attached(model)
        return unless overlay

        overlay.enabled = true if overlay.respond_to?(:enabled=) && !overlay.enabled?

        geometry = build_highlight_geometry(model, panel, face_number)
        unless geometry
          clear(model)
          return
        end

        @target = {
          model: model,
          panel_id: panel.id,
          face_number: face_number.to_i,
          expected_selection_id: expected_selection_id,
          panel_group: geometry[:panel_group],
          world_transform: geometry[:world_transform],
          perimeter_segments: geometry[:perimeter_segments],
          fill_triangles: geometry[:fill_triangles],
          target_pt: geometry[:target_pt],
          world_normal: geometry[:world_normal],
          extents: geometry[:extents]
        }
        invalidate(model)
      rescue StandardError => error
        puts "SketchUp Link: could not highlight panel face: #{error.class}: #{error.message}"
      end

      def clear(model = Sketchup.active_model)
        return unless @target

        target_model = @target[:model] || model
        @target = nil
        invalidate(target_model)
      end

      # Called from SelectionObserver whenever SketchUp's selection changes.
      # Clears the highlight immediately when the user clicks away or selects anything
      # other than the face highlighted from Panel Containers.
      def on_selection_changed(model = Sketchup.active_model)
        return if @updating_selection || @target.nil?
        return unless model

        if @target[:model] != model
          clear(model)
          return
        end

        unless selection_matches_target?(model, @target[:expected_selection_id])
          clear(model)
        end
      end

      def extents
        return Geom::BoundingBox.new unless @target

        @target[:extents] || Geom::BoundingBox.new
      end

      def draw(view)
        target = @target
        return unless target

        model = view.model
        return unless model == target[:model]

        panel_group = target[:panel_group]
        panel = SketchupLink.object_registry.find(target[:panel_id])
        unless panel.is_a?(Panel) && panel_visible?(model, panel, panel_group)
          @target = nil
          return
        end

        # Refresh cached world geometry if the panel or its container was transformed.
        current_world = world_transform_for_panel(model, panel, panel_group)
        if current_world && current_world.to_a != target[:world_transform].to_a
          refreshed = build_highlight_geometry(model, panel, target[:face_number])
          if refreshed
            target[:world_transform] = refreshed[:world_transform]
            target[:perimeter_segments] = refreshed[:perimeter_segments]
            target[:fill_triangles] = refreshed[:fill_triangles]
            target[:target_pt] = refreshed[:target_pt]
            target[:world_normal] = refreshed[:world_normal]
            target[:extents] = refreshed[:extents]
          end
        end

        draw_face_fill_3d(view, target[:fill_triangles])
        draw_face_contour_2d(view, target[:perimeter_segments])
        draw_arrow_2d(view, target[:target_pt], target[:world_normal])
      end

      private

      def panel_visible?(model, panel, panel_group)
        return false unless panel_group && panel_group.valid? && panel_group.visible?

        panel.ancestors.all? do |container|
          g = container.entity(model)
          g && g.valid? && g.visible?
        end
      end

      def ensure_attached(model)
        existing = model.overlays.find { |ov| ov.overlay_id == OVERLAY_ID } if model.respond_to?(:overlays)
        current = @overlays[model]
        return existing if existing && existing.equal?(current)

        attach(model)
      end

      def invalidate(model)
        return unless model

        view = model.active_view
        view.invalidate if view
      rescue StandardError
        nil
      end

      def selection_matches_target?(model, expected_id)
        selection = model.selection
        return false if selection.nil? || selection.empty? || expected_id.nil?

        # For face selections, every selected entity must carry the exact face ID.
        # For fallback panel selection, the panel group carrying expected_id must be selected.
        selected_ids = selection.map do |entity|
          next nil unless entity && entity.valid?

          entity.get_attribute(DICT_NAME, 'id')
        end
        return false if selected_ids.any?(&:nil?)

        selected_ids.uniq == [expected_id]
      end

      def build_highlight_geometry(model, panel, face_number)
        panel_group = panel.entity(model)
        return nil unless panel_group && panel_group.valid?

        panel_world = world_transform_for_panel(model, panel, panel_group)
        return nil unless panel_world

        u_max, v_max, _depth = panel.face_dimensions_mm(face_number)
        p0 = panel.face_point_3d(face_number, u_max / 2.0, v_max / 2.0, 0.0).transform(panel_world)
        p1 = panel.face_point_3d(face_number, u_max / 2.0, v_max / 2.0, 10.0).transform(panel_world)
        world_normal = p1 - p0
        return nil if world_normal.length <= 1e-6

        world_normal.normalize!
        fill_offset = world_normal.clone
        fill_offset.length = FILL_OFFSET_MM.mm

        in_panel_context = model.respond_to?(:active_path) && model.active_path&.last == panel_group
        face_to_world = in_panel_context ? Geom::Transformation.new : panel_world

        su_faces = panel.face_entities(face_number, model)
        perimeter_segments = []
        fill_triangles = []
        face_bounds = Geom::BoundingBox.new

        if su_faces.empty?
          corners = [
            panel.face_point_3d(face_number, 0.0, 0.0, 0.0),
            panel.face_point_3d(face_number, u_max, 0.0, 0.0),
            panel.face_point_3d(face_number, u_max, v_max, 0.0),
            panel.face_point_3d(face_number, 0.0, v_max, 0.0)
          ].map { |pt| pt.transform(panel_world) }

          perimeter_segments = [
            [corners[0], corners[1]],
            [corners[1], corners[2]],
            [corners[2], corners[3]],
            [corners[3], corners[0]]
          ]
          corners.each { |pt| face_bounds.add(pt) }
          fill_triangles = [
            corners[0], corners[1], corners[2],
            corners[0], corners[2], corners[3]
          ].map { |pt| pt.offset(fill_offset) }
          target_pt = p0
        else
          # Count outer_loop edges across all tagged coplanar faces of this canonical face:
          # shared internal seams (e.g. edge-banding strips) appear twice and are excluded.
          edge_counts = Hash.new(0)
          edge_refs = {}
          su_faces.each do |su_face|
            next unless su_face.valid?

            su_face.outer_loop.edges.each do |edge|
              next unless edge.valid?

              eid = edge.entityID
              edge_counts[eid] += 1
              edge_refs[eid] = edge
            end

            mesh = su_face.mesh
            mesh.polygons.each do |poly|
              next unless poly.length >= 3

              poly[0, 3].each do |idx|
                pt = mesh.point_at(idx.abs).transform(face_to_world)
                fill_triangles << pt.offset(fill_offset)
              end
            end
          end

          edge_counts.each do |eid, count|
            next unless count == 1

            edge = edge_refs[eid]
            a = edge.start.position.transform(face_to_world)
            b = edge.end.position.transform(face_to_world)
            perimeter_segments << [a, b]
            face_bounds.add(a, b)
          end

          target_pt = face_bounds.empty? ? p0 : face_bounds.center
        end

        extents = Geom::BoundingBox.new
        perimeter_segments.each { |a, b| extents.add(a, b) }
        extents.add(target_pt, target_pt.offset(world_normal, MAX_ARROW_MM.mm))

        {
          panel_group: panel_group,
          world_transform: panel_world,
          perimeter_segments: perimeter_segments,
          fill_triangles: fill_triangles,
          target_pt: target_pt,
          world_normal: world_normal,
          extents: extents
        }
      end

      # Resolves the panel group's world transformation safely regardless of model.active_path.
      # In SketchUp, entities directly inside model.active_entities report transformations in
      # world space, while closed ancestors/descendants report parent-local transformations.
      def world_transform_for_panel(model, panel, panel_group)
        active_path = model.respond_to?(:active_path) ? (model.active_path || []) : []
        return model.edit_transform if active_path.last == panel_group

        chain = panel.ancestors.map { |container| container.entity(model) } + [panel_group]
        return nil if chain.any? { |g| g.nil? || !g.valid? }

        active_idx = active_path.empty? ? nil : chain.index(active_path.last)
        if active_idx && active_idx < chain.length - 1
          transform = chain[active_idx + 1].transformation
          ((active_idx + 2)...chain.length).each do |i|
            transform = transform * chain[i].transformation
          end
          transform
        else
          chain.reduce(Geom::Transformation.new) { |acc, g| acc * g.transformation }
        end
      end

      def draw_face_fill_3d(view, fill_triangles)
        return if fill_triangles.nil? || fill_triangles.length < 3

        view.drawing_color = FILL_COLOR
        view.draw(GL_TRIANGLES, fill_triangles)
      end

      def draw_face_contour_2d(view, perimeter_segments)
        return if perimeter_segments.nil? || perimeter_segments.empty?

        camera = view.camera
        pts_2d = []
        perimeter_segments.each do |p1, p2|
          clipped = clip_segment_to_camera(p1, p2, camera)
          next unless clipped

          pts_2d << project_2d(view, clipped[0])
          pts_2d << project_2d(view, clipped[1])
        end
        return if pts_2d.empty?

        view.line_stipple = ''
        view.line_width = 5
        view.drawing_color = HALO_COLOR
        view.draw2d(GL_LINES, pts_2d)

        view.line_width = 3
        view.drawing_color = ACCENT_COLOR
        view.draw2d(GL_LINES, pts_2d)
      end

      def draw_arrow_2d(view, target_pt, world_normal)
        return unless target_pt && world_normal && world_normal.length > 1e-6

        camera = view.camera
        gap = [view.pixels_to_model(4, target_pt), 1.5.mm].max
        arrow_len = view.pixels_to_model(ARROW_TARGET_PIXELS, target_pt).clamp(MIN_ARROW_MM.mm, MAX_ARROW_MM.mm)

        tip_3d = target_pt.offset(world_normal, gap)
        tail_3d = target_pt.offset(world_normal, gap + arrow_len)

        clipped = clip_segment_to_camera(tail_3d, tip_3d, camera)
        return unless clipped

        tail_2d = project_2d(view, clipped[0])
        tip_2d = project_2d(view, clipped[1])
        dx = tip_2d.x - tail_2d.x
        dy = tip_2d.y - tail_2d.y
        len_2d = Math.hypot(dx, dy)

        view.line_stipple = ''

        if len_2d < MIN_PROJECTED_ARROW_PX
          draw_dot_2d(view, tip_2d, 6.5)
          return
        end

        ux = dx / len_2d
        uy = dy / len_2d
        px = -uy
        py = ux

        head_len = [ARROW_HEAD_MAX_PX, len_2d * 0.42].min
        shaft_end_2d = Geom::Point3d.new(tip_2d.x - ux * head_len, tip_2d.y - uy * head_len, 0.0)
        left_wing = Geom::Point3d.new(
          shaft_end_2d.x + px * ARROW_HEAD_HALF_W_PX,
          shaft_end_2d.y + py * ARROW_HEAD_HALF_W_PX,
          0.0
        )
        right_wing = Geom::Point3d.new(
          shaft_end_2d.x - px * ARROW_HEAD_HALF_W_PX,
          shaft_end_2d.y - py * ARROW_HEAD_HALF_W_PX,
          0.0
        )

        # Shaft with dark halo underneath for contrast against any panel color.
        view.line_width = 7
        view.drawing_color = HALO_COLOR
        view.draw2d(GL_LINES, [tail_2d, shaft_end_2d])

        view.line_width = 3
        view.drawing_color = ACCENT_COLOR
        view.draw2d(GL_LINES, [tail_2d, shaft_end_2d])

        # Filled arrowhead with dark outline.
        head_pts = [tip_2d, left_wing, right_wing]
        view.drawing_color = ACCENT_COLOR
        view.draw2d(GL_TRIANGLES, head_pts)

        view.line_width = 2
        view.drawing_color = HALO_COLOR
        view.draw2d(GL_LINE_LOOP, head_pts)
      end

      def draw_dot_2d(view, center_2d, radius_px)
        segments = 16
        ring = (0...segments).map do |i|
          angle = (2.0 * Math::PI * i) / segments
          Geom::Point3d.new(
            center_2d.x + Math.cos(angle) * radius_px,
            center_2d.y + Math.sin(angle) * radius_px,
            0.0
          )
        end
        view.drawing_color = ACCENT_COLOR
        view.draw2d(GL_POLYGON, ring)

        view.line_width = 2
        view.drawing_color = HALO_COLOR
        view.draw2d(GL_LINE_LOOP, ring)
      end

      def project_2d(view, world_pt)
        pt = view.screen_coords(world_pt)
        Geom::Point3d.new(pt.x, pt.y, 0.0)
      end

      def clip_segment_to_camera(p1, p2, camera)
        return [p1, p2] unless camera.perspective?

        eye = camera.eye
        dir = camera.direction
        near = 1.0 # 1 inch in front of camera eye

        d1 = (p1 - eye).dot(dir) - near
        d2 = (p2 - eye).dot(dir) - near
        return nil if d1 <= 0.0 && d2 <= 0.0
        return [p1, p2] if d1 >= 0.0 && d2 >= 0.0

        t = d1 / (d1 - d2)
        clipped = Geom::Point3d.linear_combination(1.0 - t, p1, t, p2)
        d1 < 0.0 ? [clipped, p2] : [p1, clipped]
      end
    end
  end
end
