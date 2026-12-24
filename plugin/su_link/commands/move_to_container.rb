require_relative 'base'

module SketchupLink
  module Commands
    # Moves a Panel or a PanelContainer (with its content) into another PanelContainer,
    # or to the model root when container_id is null. The world placement is kept.
    class MoveToContainer < Base
      def execute(request)
        require_keys(request, %w[command container_id id session_token])
        authenticate(request)

        object = SketchupLink.object_registry.get(request['id'])
        unless object.is_a?(Panel) || object.is_a?(PanelContainer)
          raise ArgumentError, "Object cannot be moved: #{request['id']}"
        end

        if request['container_id'].nil?
          previous = object.parent_container
          object.reparent(nil)
          previous&.remove_child(object.id)
          SyncQueue.changed(object.id)
        else
          container!(request['container_id']).add(object)
        end
        response('move_to_container', object: object.to_h)
      end
    end
  end
end
