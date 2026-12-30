require_relative 'base'

module SketchupLink
  module Commands
    # Uses a PanelContainer as a template: creates a deep copy (nested containers and
    # panels) with new IDs, the same colors, sizes and layout, in the same parent, GAP_MM to
    # the right of the original along X, in one undo step. The copy is selected in
    # SketchUp. Returns the copy with its content.
    class CopyProjectPanelContainer < Base
      GAP_MM = 200
      MAX_NAME_LENGTH = 200

      def execute(request)
        require_keys_with_optional(request, %i[command container_id project_id session_token], %i[name])
        authenticate(request)

        model = Sketchup.active_model
        registry = SketchupLink.object_registry
        source = container!(request[:container_id], model)
        ensure_project!(source, request[:project_id], model)
        source_group = source.entity(model)
        parent = source.parent_container

        copy = nil
        model.start_operation("Copy #{source.name}", true)
        begin
          copy = copy_tree(
            source,
            parent,
            placement_next_to(source_group),
            copy_name(request[:name], source.name),
            parent ? nil : request[:project_id],
            registry,
            model
          )
          model.commit_operation
        rescue StandardError
          model.abort_operation
          registry.reload_from_model(model)
          raise
        end

        EditContext.safe_set_active_path(model, copy.ancestors.map { |c| c.entity(model) })
        model.selection.clear
        model.selection.add(copy.entity(model))
        response('copy_project_panel_container', object: ProjectSync.container_snapshot(copy, model))
      end

      private

      def copy_tree(source, parent, transformation, name, project_id, registry, model)
        copy = PanelContainer.new(
          id: "panel-container-#{SecureRandom.hex(8)}",
          name: name,
          color: PanelColor.to_input(source.color),
          project_id: project_id,
          container_id: parent&.id
        )
        copy.create_sketchup_group(model, transformation: transformation)
        registry.add(copy)
        parent&.register_container(copy)

        source.children.each do |child|
          child_group = child.entity(model)
          next unless child_group

          if child.is_a?(Panel)
            panel = Panel.new(
              id: "panel-#{SecureRandom.hex(8)}",
              name: child.name,
              x_mm: 0, y_mm: 0, z_mm: 0,
              width_mm: child.width_mm,
              height_mm: child.height_mm,
              thickness_mm: child.thickness_mm,
              faces: child.faces.values.map(&:to_h),
              container_id: copy.id,
              create_geometry: false
            )
            copied_drillings = registry.drillings_for_panel(child.id).map do |src|
              Drilling.new(
                id: "drilling-#{SecureRandom.hex(8)}",
                panel_id: panel.id,
                face_number: src.face_number,
                reference_edge: src.reference_edge,
                edge_offset_mm: src.edge_offset_mm,
                name: src.name,
                preset: src.preset,
                applied: src.applied,
                position: src.position,
                line: src.line ? src.line.dup : nil,
                holes: src.holes.map(&:dup)
              )
            end
            registry.set_panel_drillings(panel.id, copied_drillings, model) unless copied_drillings.empty?
            copied_cutouts = registry.cutouts_for_panel(child.id).map do |src|
              Cutout.new(
                id: "cutout-#{SecureRandom.hex(8)}",
                panel_id: panel.id,
                face_number: src.face_number,
                reference_edge: src.reference_edge,
                name: src.name,
                preset: src.preset,
                applied: src.applied,
                position: src.position,
                shapes: src.shapes.map(&:dup)
              )
            end
            registry.set_panel_cutouts(panel.id, copied_cutouts, model) unless copied_cutouts.empty?
            # Child transformations are relative to the container, so the layout is kept.
            panel.sync_geometry(false, transformation: child_group.transformation)
            registry.add(panel)
            copy.register_panel(panel)
          else
            copy_tree(child, copy, child_group.transformation, child.name, nil, registry, model)
          end
        end
        copy
      end

      # Bounds are in the parent's coordinates, like the group transformation.
      def placement_next_to(source_group)
        offset = source_group.bounds.width + GAP_MM.mm
        Geom::Transformation.translation([offset, 0, 0]) * source_group.transformation
      end

      def copy_name(requested, source_name)
        name = requested.is_a?(String) && !requested.strip.empty? ? requested.strip : "#{source_name} (копия)"
        name[0, MAX_NAME_LENGTH]
      end
    end
  end
end
