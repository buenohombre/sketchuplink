require_relative 'base'
require_relative 'add_panel'

module SketchupLink
  module Commands
    # Adds a panel of the given size to a PanelContainer of a project. The panel is placed
    # to the right of the container's panels (GAP_MM apart), so it does not overlap them;
    # the user then moves it. Returns the container with its content.
    class AddProjectPanel < Base
      GAP_MM = 50

      def execute(request)
        require_keys_with_optional(
          request,
          %i[command container_id height_mm project_id session_token thickness_mm width_mm],
          %i[name]
        )
        authenticate(request)

        model = Sketchup.active_model
        container = container!(request[:container_id], model)
        ensure_project!(container, request[:project_id], model)

        AddPanel.new.create_panel(
          width_mm: request[:width_mm],
          height_mm: request[:height_mm],
          thickness_mm: request[:thickness_mm],
          x_mm: next_free_x_mm(container, model),
          container_id: container.id,
          name: request[:name]
        )

        response('add_project_panel', object: ProjectSync.container_snapshot(container, model))
      end

      private

      def next_free_x_mm(container, model)
        registry = SketchupLink.object_registry
        right_edges = container.panel_ids.map do |panel_id|
          panel = registry.find(panel_id)
          panel.x_mm + panel.width_mm if panel.is_a?(Panel) && panel.entity(model)
        end.compact
        right_edges.empty? ? 0 : right_edges.max + GAP_MM
      end
    end
  end
end
