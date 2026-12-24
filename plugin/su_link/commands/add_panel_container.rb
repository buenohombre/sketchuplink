require_relative 'base'

module SketchupLink
  module Commands
    # Creates a PanelContainer (at the model root or inside container_id) and moves the
    # given panels and containers into it, keeping their world placement.
    class AddPanelContainer < Base
      def execute(request)
        require_keys_with_optional(
          request,
          %w[command session_token],
          %w[name color panel_ids container_ids container_id]
        )
        authenticate(request)

        model = Sketchup.active_model
        registry = SketchupLink.object_registry
        parent = container!(request['container_id']) unless request['container_id'].nil?
        members = %w[panel_ids container_ids].flat_map do |key|
          ids = request.fetch(key, [])
          raise ArgumentError, "#{key} must be a JSON array." unless ids.is_a?(Array)
          raise ArgumentError, "#{key} cannot contain duplicates." unless ids.uniq.length == ids.length

          expected = key == 'panel_ids' ? Panel : PanelContainer
          ids.map do |id|
            object = registry.get(id)
            raise ArgumentError, "Object is not a #{expected.name.split('::').last}: #{id}" unless object.is_a?(expected)

            object
          end
        end

        container = PanelContainer.new(
          id: "panel-container-#{SecureRandom.hex(8)}",
          name: request['name'],
          color: request['color'],
          container_id: parent&.id
        )

        model.start_operation("Create #{container.name}", true)
        begin
          container.create_sketchup_group(model)
          registry.add(container)
          parent&.register_container(container)
          members.each { |object| container.add(object, start_operation: false) }
          model.commit_operation
        rescue StandardError
          model.abort_operation
          registry.reload_from_model(model)
          raise
        end

        response('add_panel_container', object: container.to_h)
      end
    end
  end
end
