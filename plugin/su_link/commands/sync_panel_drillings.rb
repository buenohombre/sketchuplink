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

        EditContext.with_panel_closed(model, panel) do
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
