require_relative 'base'

module SketchupLink
  module Commands
    # Synchronizes all Drilling objects belonging to a single Panel and rebuilds that
    # panel's SketchUp geometry (marking lines and, for applied drillings, real 3D holes).
    class SyncPanelDrillings < Base
      def execute(request)
        require_keys(request, %w[command drillings panel_id session_token])
        authenticate(request)

        panel_id = request['panel_id']
        validate_id!(panel_id, 'panel_id')

        raw_drillings = request['drillings']
        raise ArgumentError, 'drillings must be a JSON array.' unless raw_drillings.is_a?(Array)

        drillings = raw_drillings.map do |item|
          drilling = Drilling.from_hash(item)
          validate_id!(drilling.id, 'drilling id')
          if drilling.panel_id != panel_id
            raise ArgumentError, "Drilling #{drilling.id} references panel #{drilling.panel_id}, expected #{panel_id}."
          end
          drilling
        end

        model = Sketchup.active_model
        registry = SketchupLink.object_registry
        panel = registry.find(panel_id)
        unless panel.is_a?(Panel) && panel.entity(model)
          raise ArgumentError, "Panel #{panel_id} is not in the SketchUp model. Load the project first."
        end

        panel_group = panel.entity(model)
        selected_drilling_id = nil
        selected_hole_index = nil
        was_editing_panel = model.respond_to?(:active_path) && model.active_path&.include?(panel_group)
        if was_editing_panel
          model.selection.each do |entity|
            next unless entity.is_a?(Sketchup::Group) && entity.valid?

            did = entity.get_attribute(DICT_NAME, 'drilling_id')
            if did
              selected_drilling_id = did
              selected_hole_index = entity.get_attribute(DICT_NAME, 'hole_index')
              break
            end
          end
          ancestor_groups = panel.ancestors.map { |c| c.entity(model) }.compact
          model.active_path = ancestor_groups.empty? ? nil : ancestor_groups if model.respond_to?(:active_path=)
        end

        model.start_operation("Sync drillings for #{panel_id}", true)
        begin
          registry.set_panel_drillings(panel_id, drillings, model)
          panel.rebuild_geometry(model)
          model.commit_operation
        rescue StandardError
          model.abort_operation
          registry.reload_from_model(model)
          raise
        end

        if was_editing_panel && selected_drilling_id && model.respond_to?(:active_path=)
          rebuilt_drilling = panel.drilling_group(selected_drilling_id, model)
          ancestor_groups = panel.ancestors.map { |c| c.entity(model) }
          if rebuilt_drilling && ancestor_groups.none?(&:nil?)
            rebuilt_hole = selected_hole_index ? panel.hole_group(selected_drilling_id, selected_hole_index, model) : nil
            if rebuilt_hole
              model.active_path = ancestor_groups + [panel.entity(model), rebuilt_drilling]
              model.selection.clear
              model.selection.add(rebuilt_hole)
            else
              model.active_path = ancestor_groups + [panel.entity(model)]
              model.selection.clear
              model.selection.add(rebuilt_drilling)
            end
          end
        end

        response(
          'sync_panel_drillings',
          panel_id: panel_id,
          drillings: registry.drillings_for_panel(panel_id).map(&:to_h)
        )
      end
    end
  end
end
