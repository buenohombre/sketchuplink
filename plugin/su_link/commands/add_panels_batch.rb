require_relative 'base'
require_relative 'add_panel'

module SketchupLink
  module Commands
    # Creates up to 1000 panels in one undo step. Each item: width_mm, height_mm,
    # thickness_mm, optional x_mm/y_mm/z_mm and container_id.
    class AddPanelsBatch < Base
      def execute(request)
        require_keys(request, %w[command panels session_token])
        authenticate(request)

        panels = request['panels']
        raise ArgumentError, 'panels must be a JSON array.' unless panels.is_a?(Array)
        raise ArgumentError, 'Batch cannot contain more than 1000 panels.' if panels.length > 1000

        model = Sketchup.active_model
        creator = AddPanel.new
        created = []
        model.start_operation('Create Panel Batch', true)
        begin
          panels.each do |properties|
            raise ArgumentError, 'Each panel must be a JSON object.' unless properties.is_a?(Hash)

            properties = HashUtils.symbolize_keys(properties)
            created << creator.create_panel(
              width_mm: properties[:width_mm],
              height_mm: properties[:height_mm],
              thickness_mm: properties[:thickness_mm],
              x_mm: properties.fetch(:x_mm, 0),
              y_mm: properties.fetch(:y_mm, 0),
              z_mm: properties.fetch(:z_mm, 0),
              container_id: properties[:container_id],
              start_operation: false
            ).to_h
          end
          model.commit_operation
        rescue StandardError
          model.abort_operation
          SketchupLink.object_registry.reload_from_model(model)
          raise
        end

        response('add_panels_batch', objects: created)
      end
    end
  end
end
