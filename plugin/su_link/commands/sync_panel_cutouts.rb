require_relative 'base'

module SketchupLink
  module Commands
    # Synchronizes all Cutout objects belonging to a single Panel and rebuilds that
    # panel's SketchUp geometry (cutout markup and, for applied cutouts, 3D through-cuts).
    class SyncPanelCutouts < Base
      def execute(request)
        require_keys(request, %w[command cutouts panel_id session_token])
        authenticate(request)

        panel_id = request['panel_id']
        validate_id!(panel_id, 'panel_id')

        raw_cutouts = request['cutouts']
        raise ArgumentError, 'cutouts must be a JSON array.' unless raw_cutouts.is_a?(Array)

        cutouts = raw_cutouts.map do |item|
          cutout = Cutout.from_hash(item)
          validate_id!(cutout.id, 'cutout id')
          if cutout.panel_id != panel_id
            raise ArgumentError, "Cutout #{cutout.id} references panel #{cutout.panel_id}, expected #{panel_id}."
          end
          cutout
        end

        model = Sketchup.active_model
        registry = SketchupLink.object_registry
        panel = registry.find(panel_id)
        unless panel.is_a?(Panel) && panel.entity(model)
          raise ArgumentError, "Panel #{panel_id} is not in the SketchUp model. Load the project first."
        end

        EditContext.with_panel_closed(model, panel) do
          model.start_operation("Sync cutouts for #{panel_id}", true)
          begin
            registry.set_panel_cutouts(panel_id, cutouts, model)
            panel.rebuild_geometry(model)
            model.commit_operation
          rescue StandardError
            model.abort_operation
            registry.reload_from_model(model)
            raise
          end
        end

        response(
          'sync_panel_cutouts',
          panel_id: panel_id,
          cutouts: registry.cutouts_for_panel(panel_id).map(&:to_h)
        )
      end
    end
  end
end
